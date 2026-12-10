using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方的版图靠血缘合、靠宣称争(用户 2026-12-10："西方太容易统一""统一尽量按血缘来")。
// 查存档(盛唐世界 482 年)：西方 119 城七成三归两个封建帝国，近五十年易主六十一城，四十四座是天下统一战争打下的，
// 余下多是"实力两倍就开战、三城以内整国吞并"的寻常战争；靠联姻、入继合起来的一起也没有。问答定下：
//   · 西方不打天下统一战争：行封建制的(帝国按核心)不问鼎、不收拾残局，打着的统一中辍(见 UnificationSystem)；
//   · 开战要宣称：血亲宣称(RoyalMarriageSystem.HasClaim)、法理宣称(WarGoalSystem.Claimed)、异教之国三者有一，
//     没有宣称、实力再强也不开战；有血亲宣称的打继承之战(攻下都城兼领王位成共主)，有法理宣称的只收那一块法理里的城，
//     异教之国割接壤的一两座城；不再整国吞并、不再逼为附庸(见 WarGoalSystem.Decide、WarObjective.SetReclaim、WarSettlement.AutoClaim)；
//   · 恶名与反霸同盟：攻占别国的城记恶名，每年衰减；恶名到 CoalitionInfamy，够得着它的西方诸国结成反霸同盟——
//     它打同盟里的一国，其余出兵相援；它要向同盟里的国开战，实力得压过整个同盟；帝国议会对恶名重的皇帝开战多投反对；
//     恶名降到 DissolveInfamy 以下同盟散去；
//   · 共主日久合并：同奉一君满两代(或五十年)、同文化、接壤的几国，不必先行中央集权也能统合成一国
//     (见 EmpireCraftPlotsAddition.CanCombineKingdoms)；
//   · 共主因继承再分：文化不同的小邦，每逢共主更替有三分之一不奉新君、另立本国宗亲(见 EmpireCraftKingdomBehCheckHeir.ForeignRealm)；
//   · 女儿可继承(封建制本来就许)：议婚时西方王室更看重女储君、女王，好让子女兼承两国(见 RoyalMarriageSystem)。
public static class WesternRealm
{
    // 攻占一座城记的恶名；收回本方法理的城减半
    public const float InfamyPerCity = 10f, ClaimedInfamyShare = 0.5f;
    // 恶名每年留下的份额(七年左右减半)
    public const float InfamyKeep = 0.9f;
    // 恶名到多少结成反霸同盟、降到多少散去；至少几国才结得成
    public const float CoalitionInfamy = 30f, DissolveInfamy = 12f;
    public const int CoalitionMinMembers = 2;
    // 开战要实力不弱于对方几成(有宣称时)
    public const float ClaimStrength = 0.8f;
    // 共主满几位君主、或多少年算日久
    public const int MatureReigns = 2, MatureYears = 50;
    // 文化不同的小邦每逢共主更替不奉新君的几率(按 1/RejectOneIn)
    public const int RejectOneIn = 3;

    private static int _months;
    private static readonly HashSet<long> JoinedWars = new();
    private static readonly HashSet<(long kingdom, long ruler)> RejectLogged = new();

    public static void ResetWorldState()
    {
        _months = 0;
        JoinedWars.Clear();
        RejectLogged.Clear();
    }

    // 一家之主：附庸往上算到宗主，帝国成员算到帝国核心
    private static Kingdom Top(Kingdom kingdom) => EmpireCoreControl.Sovereign(kingdom) ?? kingdom;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    // 适用西方规矩：本国(帝国按核心、附庸按宗主)行封建制
    public static bool Applies(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        Kingdom top = Top(kingdom);
        return top?.GetRegime()?.type == RegimeType.Feudalism;
    }

    #region 宣称与开战

    // 法理宣称：对方手里有本方宣称的城(宣称口径见 WarGoalSystem.ClaimsTitle，不看「先收法理」法则开没开)
    public static bool HasDeJureClaim(Kingdom attacker, Kingdom target) =>
        Alive(attacker) && Alive(target) && WarGoalSystem.Claimed(attacker, target.cities).Count > 0;

    // 异教之国
    public static bool Infidel(Kingdom attacker, Kingdom target) =>
        attacker.hasReligion() && target.hasReligion() && attacker.religion != target.religion;

    // 开战的由头：血亲宣称、法理宣称、异教，三者有一
    public static bool HasCasusBelli(Kingdom attacker, Kingdom target) =>
        RoyalMarriageSystem.HasClaim(attacker, target) || HasDeJureClaim(attacker, target) || Infidel(attacker, target);

    // 西方之国能不能向对方开战(FeudalVassalService.CanDeclareExternalWar 与原版挑目标都经这里)：
    // 要有由头、实力不弱于对方八成；对方在针对本国的反霸同盟里，实力还得压过整个同盟
    public static bool MayDeclare(Kingdom attacker, Kingdom target, double ours, double theirs)
    {
        if (!HasCasusBelli(attacker, target)) return false;
        if (ours < theirs * ClaimStrength) return false;
        if (InCoalitionAgainst(target, attacker) && ours <= CoalitionPower(attacker)) return false;
        return true;
    }

    public static bool MayDeclare(Kingdom attacker, Kingdom target) =>
        MayDeclare(attacker, target, FeudalVassalService.GetWarPower(attacker, false), FeudalVassalService.GetWarPower(target, true));

    // 西方攻方的战争目标(统一战争、圣战改宗另算，见 WarGoalSystem.Decide)：
    // 法理宣称 → 收复(只收一块法理，见 WarObjective.SetReclaim)；血亲宣称 → 扶立(能兼领就升为继承之战)；
    // 异教之国、兵力够 → 割接壤的一两座城；别的只求赔款
    public static WarGoal GoalFor(Kingdom attacker, Kingdom defender, float strength, bool claimed)
    {
        if (claimed) return WarGoal.收复;
        if (!defender.IsEmpire() && RoyalMarriageSystem.HasClaim(attacker, defender) && strength >= ClaimStrength) return WarGoal.扶立;
        if (Infidel(attacker, defender) && strength >= ClaimStrength) return WarGoal.割地;
        return WarGoal.赔款;
    }

    #endregion

    #region 恶名与反霸同盟

    public static float Infamy(Kingdom kingdom)
    {
        Kingdom top = Alive(kingdom) ? Top(kingdom) : null;
        return top == null ? 0f : top.GetOrCreate().west_infamy;
    }

    // 城易主之前调(AdministrativeControlSystem.MarkConquered)：西方之国从别家手里打下一座城，记恶名
    public static void OnConquered(City city, Kingdom receiver)
    {
        if (city?.data == null || !Alive(receiver) || !Applies(receiver)) return;
        Kingdom from = city.kingdom;
        if (!Alive(from)) return;
        Kingdom taker = Top(receiver), loser = Top(from);
        if (taker == null || taker == loser) return;
        // 平叛收回的不算
        if (taker.GetEmpire() is Empire empire && from.HasRebelledAgainst(empire)) return;
        float add = InfamyPerCity;
        if (WarGoalSystem.Claimed(taker, new[] { city }).Count > 0) add *= ClaimedInfamyShare;
        taker.GetOrCreate().west_infamy += add;
    }

    // target 在针对 aggressor 的反霸同盟里
    public static bool InCoalitionAgainst(Kingdom target, Kingdom aggressor)
    {
        if (!Alive(target) || !Alive(aggressor)) return false;
        Kingdom top = Top(target), foe = Top(aggressor);
        return top != null && foe != null && top.GetOrCreate().west_coalition_against == foe.id;
    }

    public static List<Kingdom> CoalitionAgainst(Kingdom aggressor)
    {
        Kingdom foe = Alive(aggressor) ? Top(aggressor) : null;
        if (foe == null) return new List<Kingdom>();
        return World.world.kingdoms.list.Where(kingdom => Alive(kingdom) && kingdom.GetOrCreate().west_coalition_against == foe.id).ToList();
    }

    public static double CoalitionPower(Kingdom aggressor) =>
        CoalitionAgainst(aggressor).Sum(member => FeudalVassalService.GetWarPower(member, true));

    // 帝国议会对皇帝发起的仗多几分反对(见 HolyRomanSystem.Stance)：恶名越重越不肯，没有宣称的仗再减
    public static float DietReluctance(Kingdom core, Kingdom subject)
    {
        if (!Alive(core) || !Alive(subject) || !Applies(core)) return 0f;
        float score = Math.Min(0.6f, Infamy(core) / 80f);
        if (!HasCasusBelli(core, subject)) score += 0.3f;
        return score;
    }

    private static void YearlyInfamy()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.west_infamy > 0f)
            {
                data.west_infamy *= InfamyKeep;
                if (data.west_infamy < 0.5f) data.west_infamy = 0f;
            }
        }
        // 散去：针对的国没了、不再是一家之主，或恶名降下来了
        var targets = new Dictionary<long, List<Kingdom>>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            long against = kingdom.GetOrCreate().west_coalition_against;
            if (against < 0) continue;
            if (!targets.TryGetValue(against, out List<Kingdom> list)) targets[against] = list = new List<Kingdom>();
            list.Add(kingdom);
        }
        foreach (var pair in targets)
        {
            Kingdom foe = World.world.kingdoms.get(pair.Key);
            bool keep = Alive(foe) && Top(foe) == foe && foe.GetOrCreate().west_infamy >= DissolveInfamy;
            if (keep)
            {
                // 自己成了它的附庸、同一帝国的，退出
                foreach (Kingdom member in pair.Value.Where(member => Top(member) != member || member.IsInSameEmpire(foe)))
                    member.GetOrCreate().west_coalition_against = -1L;
                continue;
            }
            foreach (Kingdom member in pair.Value) member.GetOrCreate().west_coalition_against = -1L;
            if (Alive(foe))
            {
                string text = string.Format(LM.Get("west_coalition_dissolved"), foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, foe);
                LogService.LogInfo($"[EmpireCraft][西方] 针对 {foe.GetKingdomName()} 的反霸同盟散去(恶名 {foe.GetOrCreate().west_infamy:0})");
            }
        }
        // 结成：恶名到了的西方一家之主，够得着它、跟它没有姻亲同盟这类关系、还没入别的同盟的西方诸国结盟
        foreach (Kingdom foe in World.world.kingdoms.list.ToList())
        {
            if (!Alive(foe) || Top(foe) != foe || !Applies(foe) || foe.GetOrCreate().west_infamy < CoalitionInfamy) continue;
            List<Kingdom> existing = CoalitionAgainst(foe);
            List<Kingdom> joiners = World.world.kingdoms.list
                .Where(kingdom => Alive(kingdom) && kingdom != foe && Top(kingdom) == kingdom && Applies(kingdom) &&
                                  kingdom.GetOrCreate().west_coalition_against < 0 && !kingdom.IsInSameEmpire(foe) &&
                                  !WarGate.Forbidden(kingdom, foe) && WarReach.Reachable(kingdom, foe))
                .ToList();
            if (existing.Count + joiners.Count < CoalitionMinMembers || joiners.Count == 0) continue;
            foreach (Kingdom member in joiners)
            {
                member.GetOrCreate().west_coalition_against = foe.id;
                member.GetOrCreate().west_coalition_since = World.world.getCurWorldTime();
            }
            if (existing.Count == 0)
            {
                string names = string.Join("、", joiners.Take(3).Select(member => member.GetKingdomName()));
                string text = string.Format(LM.Get("west_coalition_formed"), names, joiners.Count, foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, foe);
            }
            LogService.LogInfo($"[EmpireCraft][西方] {foe.GetKingdomName()} 恶名 {foe.GetOrCreate().west_infamy:0}，" +
                               $"反霸同盟新加入 {joiners.Count} 国，共 {existing.Count + joiners.Count} 国");
        }
    }

    // 每月：受反霸同盟针对的国攻打同盟里的一国，其余出兵相援(每场仗只拉一回)
    private static void MonthlyCoalitionAid()
    {
        var byFoe = new Dictionary<long, List<Kingdom>>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            long against = kingdom.GetOrCreate().west_coalition_against;
            if (against < 0) continue;
            if (!byFoe.TryGetValue(against, out List<Kingdom> list)) byFoe[against] = list = new List<Kingdom>();
            list.Add(kingdom);
        }
        foreach (var pair in byFoe)
        {
            Kingdom foe = World.world.kingdoms.get(pair.Key);
            if (!Alive(foe)) continue;
            foreach (War war in foe.getWars().ToList())
            {
                if (war?.data == null || !war.isAlive() || war.hasEnded() || JoinedWars.Contains(war.data.id)) continue;
                if (!war.isAttacker(foe) || war.main_defender == null || !pair.Value.Contains(Top(war.main_defender))) continue;
                JoinedWars.Add(war.data.id);
                int joined = 0;
                foreach (Kingdom member in pair.Value)
                {
                    if (war.hasKingdom(member)) continue;
                    war.joinDefenders(member);
                    if (war.hasKingdom(member)) joined++;
                }
                if (joined == 0) continue;
                string text = string.Format(LM.Get("west_coalition_aid"), joined, war.main_defender.GetKingdomName(), foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, war.main_defender);
                LogService.LogInfo($"[EmpireCraft][西方] 反霸同盟 {joined} 国援助 {war.main_defender.GetKingdomName()} 抗击 {foe.GetKingdomName()}「{war.data.name}」");
            }
        }
    }

    #endregion

    #region 共主

    // 每年：同奉一君的几国记下从何时起、经历了几位共主
    private static void YearlyUnions()
    {
        double now = World.world.getCurWorldTime();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            PersonView ruler = kingdom.HasRulerPerson() ? kingdom.RulerPerson() : default;
            bool shared = ruler.Alive && !kingdom.IsEmpire() && PersonalUnionService.IsUnionRegime(kingdom) &&
                          PersonalUnionService.GetRealms(ruler).Count(realm => realm != kingdom && Alive(realm) &&
                                                                           PersonalUnionService.IsUnionRegime(realm) && !realm.IsEmpire()) > 0;
            if (!shared)
            {
                data.union_shared_since = -1d;
                data.union_shared_reigns = 0;
                data.union_shared_ruler = -1L;
                continue;
            }
            if (data.union_shared_since < 0d)
            {
                data.union_shared_since = now;
                data.union_shared_reigns = 1;
                data.union_shared_ruler = ruler.Id;
            }
            else if (data.union_shared_ruler != ruler.Id)
            {
                data.union_shared_reigns++;
                data.union_shared_ruler = ruler.Id;
            }
        }
    }

    // 共主日久：同奉一君满 MatureReigns 位或 MatureYears 年
    public static bool UnionMatured(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        var data = kingdom.GetOrCreate();
        return data.union_shared_since >= 0d &&
               (data.union_shared_reigns >= MatureReigns || Date.getYearsSince(data.union_shared_since) >= MatureYears);
    }

    // 统合封国(见 EmpireCraftPlotsAddition.CanCombineKingdoms)：没行中央集权的西方共主，几国都日久、同文化、彼此接壤才合得成一国
    public static bool UnionMayMerge(List<Kingdom> realms)
    {
        if (realms == null || realms.Count < 2 || realms.Any(realm => !Alive(realm) || !UnionMatured(realm) ||
                                                              realm.GetRegime()?.type != RegimeType.Feudalism)) return false;
        string culture = CultureService.GetRealmCulture(realms[0]);
        if (realms.Any(realm => CultureService.GetRealmCulture(realm) != culture)) return false;
        return realms.All(realm => realms.Any(other => other != realm && realm.IsNeighbourWith(other)));
    }

    // 共主因继承再分(见 EmpireCraftKingdomBehCheckHeir.ForeignRealm)：kingdom 要不要拒奉 realm 的君主为本国之君。
    // 两国都行封建、文化不同，kingdom 是较小的一国，按 (本国, 那位君主) 定下的三分之一拒奉——同一位君主每回问答案都一样
    public static bool UnionRejects(Kingdom kingdom, Kingdom realm)
    {
        if (!Alive(kingdom) || !Alive(realm) || kingdom == realm || kingdom.IsEmpire() || realm.IsEmpire()) return false;
        if (kingdom.GetRegime()?.type != RegimeType.Feudalism || realm.GetRegime()?.type != RegimeType.Feudalism) return false;
        if ((kingdom.cities?.Count ?? 0) > (realm.cities?.Count ?? 0)) return false;
        if (CultureService.GetRealmCulture(kingdom) == CultureService.GetRealmCulture(realm)) return false;
        PersonView ruler = realm.RulerPerson();
        if (!ruler.Exists) return false;
        ulong hash = unchecked((ulong)kingdom.id * 2654435761UL ^ (ulong)ruler.Id * 40503UL);
        if (hash % RejectOneIn != 0UL) return false;
        if (RejectLogged.Count > 2000) RejectLogged.Clear();
        if (RejectLogged.Add((kingdom.id, ruler.Id)))
            LogService.LogInfo($"[EmpireCraft][西方] {kingdom.GetKingdomName()} 不奉 {realm.GetKingdomName()} 之君 {ruler.Name} 为本国之君(文化不同)，另立本国宗亲");
        return true;
    }

    #endregion

    // RoyalHouseSystem 每月调
    public static void Monthly()
    {
        if (World.world?.kingdoms == null) return;
        using var timing = FrameProfiler.Measure("西方·反霸与共主");
        try
        {
            MonthlyCoalitionAid();
            if (++_months % 12 != 0) return;
            YearlyInfamy();
            YearlyUnions();
            WesternTitles.Yearly();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][西方] 月结失败: {exception.Message}");
        }
    }
}
