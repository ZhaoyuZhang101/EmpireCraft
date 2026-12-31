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
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 圣战(每个宗教每年随教权结算检定一次；同一宗教同时只有一场，打完冷却 15 年；
// 圣地不在手里时只冷却几年，见 CrusadeReadyAt)：
//   · 号召者：教廷(流亡的也算)；圣地丢了没有教廷时，由本宗教最强的国家(帝国按中央)号召。地方教会、不据圣地的教派不号召
//     (号召力在本宗，见 CallsHolyWar、PapacySystem.Seats)。
//   · 目标(依次检定，满足一项就有一半可能号召)：
//       收复圣地——圣地不在本教手里(不论教权，号召者在打别的仗也发)；再是另记的那处圣战目标(CrusadeCity，如耶路撒冷)被异教国家占着(教权 30 以上)；
//       援救同教——同宗教国家被异教国家攻打、已经丢了城(教权 50 以上)，讨伐攻方；
//       讨伐异端——被绝罚满两年、拒不悔罪的帝国(教权 50 以上)；
//       庇护异端、境内异端又多的国家(教权 50 以上，见 HeresySystem)，排在另记的那处圣战目标之前；
//       东征异教——教权 80 以上、号召者太平无事时，打与本宗教国家接壤的异教国家里城最多的一个。
//   · 响应：同宗教各国(帝国按中央，被绝罚的、大分裂中奉对立教宗的除外，见 PapacySystem.Antipope)按 35%、教宗加冕过 +25%、西方文化 +10%、离号召者每 20 块地 -5% 检定加入攻方，最多八国；
//     被讨伐方的同教国家(异教时)按三成检定加入守方，最多五国(护教圣战)。攻下的城改信攻方宗教(见 CityPatch)。
//   · 结局：开战目标为割地，攻方占了一半以上的城归占领者；收复圣地时圣地交给教廷(没有教廷就交给号召者)，
//     收复的是另记的那处时先归出力最多的同教国。土地分完后骑士团在那里、或在打下的异教边地立国(见 PapacySystem.OrderCharter)。
//     攻方胜：教权 +15，参战的帝国正统上升；攻方未胜：教权 -10，圣战失利次数 +1(宗教改革的苗头)。
public static partial class PapacySystem
{
    public const int CrusadeHolyLand = 1, CrusadeRescue = 2, CrusadeHeretic = 3, CrusadeInfidel = 4;

    private const float CrusadeChance = 0.5f;
    private const int CrusadeCooldownYears = 15;
    private const int MaxResponders = 8, MaxDefenders = 5;
    private const double SecondsPerYear = 60d;

    public static War ActiveCrusade(Religion religion)
    {
        if (religion?.data == null) return null;
        long id = religion.GetOrCreate().CrusadeWarId;
        War war = id >= 0 ? World.world.wars.get(id) : null;
        return war != null && war.isAlive() && !war.hasEnded() ? war : null;
    }

    // 几时能再号召圣战。圣地不在手里的等不了那么久：前一场打完 reclaim_cooldown_years 年就能为收复圣地再号召
    public static double CrusadeReadyAt(Religion religion)
    {
        double until = religion.GetOrCreate().CrusadeCooldownUntil;
        int years = Math.Min(ReligionTenets.Succession.reclaim_cooldown_years, CrusadeCooldownYears);
        return until >= 0d && LostHolySite(religion) != null ? until - (CrusadeCooldownYears - years) * SecondsPerYear : until;
    }

    // 圣战要收复的城：本宗另记了一处的取那处(真实地图天主教会是耶路撒冷，圣地仍是罗马——用户 2026-11-08 选
    // "罗马是圣地，耶城作圣战目标")，没记就是圣地。教派随本宗
    public static City CrusadeCity(Religion religion)
    {
        Religion root = ReligionSphere.Root(religion);
        if (root?.data == null) return null;
        long id = root.GetOrCreate().CrusadeCityId;
        City city = id >= 0 ? World.world.cities.get(id) : null;
        return city?.data != null && !city.isRekt() ? city : root.GetCity();
    }

    // 圣战目标被异教占着：圣地被本宗以外的人占着就算(教派占着圣地也要收复)；另记的那处(耶路撒冷)被同出一宗的教派占着不算
    private static bool HolyLandLost(Religion religion, City city)
    {
        Kingdom holder = city?.kingdom;
        if (city?.data == null || city.isRekt() || holder?.data == null || holder.wild || holder.religion == religion) return false;
        return city == ReligionSphere.HolySite(religion) || ReligionSphere.Root(holder.religion) != ReligionSphere.Root(religion);
    }

    private static void TryCrusade(Religion religion)
    {
        if (!CallsHolyWar(religion)) return;
        var data = religion.GetOrCreate();
        double now = World.world.getCurWorldTime();
        if (ActiveCrusade(religion) != null || now < CrusadeReadyAt(religion)) return;
        float authority = Authority(religion);
        Kingdom papacy = Papacy(religion);
        Kingdom caller = papacy != null && !IsCaptive(religion) ? papacy : Strongest(religion);
        if (caller == null || caller.hasEnemies() && papacy != null && LostHolySite(religion) == null) return;
        (Kingdom target, int kind) = FindTarget(religion, caller, authority);
        if (target == null || target == caller || UnityEngine.Random.value >= (kind == CrusadeHolyLand && RelicSystem.RoadCut(religion) ? RelicRules.Config.cut_chance : CrusadeChance)) return;
        Declare(religion, caller, target, kind);
    }

    private static (Kingdom target, int kind) FindTarget(Religion religion, Kingdom caller, float authority)
    {
        // 圣地丢了先收复圣地，教权再低也号召得动；再轮到另记的那处
        if (LostHolySite(religion) is { } site) return (Realm(site.kingdom), CrusadeHolyLand);
        // 庇护异端的国家(见 HeresySystem)：先于另记的那处，那处往往长年在异教手里，排在后面就永远轮不到
        if (HeresySystem.CrusadeTarget(religion, authority) is Kingdom shelter && shelter != caller) return (shelter, CrusadeHeretic);
        City holy = CrusadeCity(religion);
        if (HolyLandLost(religion, holy) && authority >= RelicRules.Config.Authority(RelicSystem.RoadCut(religion))) return (Realm(holy.kingdom), CrusadeHolyLand);
        // 讨伐异端：宗教改革分出去的国教会
        if (authority >= 40f && HereticTarget(religion) is Kingdom heretic) return (heretic, CrusadeHeretic);
        if (authority < 50f) return (null, 0);
        foreach (War war in World.world.wars)
        {
            if (war == null || war.hasEnded()) continue;
            Kingdom attacker = war.main_attacker, defender = war.main_defender;
            if (attacker?.data == null || defender?.data == null || defender.religion != religion ||
                attacker.religion == religion || !attacker.hasReligion()) continue;
            if (WarSituation.CitiesLost(war, defender) > 0) return (Realm(attacker), CrusadeRescue);
        }
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
        {
            // 对立教宗下的绝罚不算(见 PapacySystem.Antipope)
            if (empire?.data == null || empire.IsArchived() || ReligionOf(empire) != religion || !IsExcommunicated(empire) ||
                State(empire).banned_by_rival) continue;
            if (Date.getYearsSince(State(empire).excommunicated_at) >= 2) return (empire.CoreKingdom, CrusadeHeretic);
        }
        if (authority < 80f || caller.hasEnemies()) return (null, 0);
        // 按各国所奉认，不用原版的 religion.kingdoms(独立服务器里是空的，东征异教一次也发不出)；对方是帝国的按全体成员算接壤
        List<Kingdom> faithful = World.world.kingdoms.Where(member => member?.data != null && !member.isRekt() && !member.wild &&
                                                                   member.religion == religion).ToList();
        Kingdom best = null;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || !kingdom.hasReligion() ||
                kingdom.religion == religion || Realm(kingdom) != kingdom) continue;
            if (!faithful.Any(member => kingdom.IsNeighbourWith(member))) continue;
            if (best == null || kingdom.cities.Count > best.cities.Count) best = kingdom;
        }
        return (best, CrusadeInfidel);
    }

    internal static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    // 本宗教最强的国家(帝国按中央)
    private static Kingdom Strongest(Religion religion) =>
        World.world.kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild &&
                                              kingdom.religion == religion && Realm(kingdom) == kingdom)
            .OrderByDescending(kingdom => kingdom.GetEmpire()?.countCities() ?? kingdom.cities.Count).FirstOrDefault();

    // 受理了(开战或开始集结)返回 true
    private static bool Declare(Religion religion, Kingdom caller, Kingdom target, int kind)
    {
        // 远距离不开战：领兵的国(帝国按全体成员)与目标接壤或隔海相望才发；教廷够不着就由够得着的同教国领兵(见 CrusadeLeader)
        Kingdom summoner = caller;
        caller = CrusadeLeader(religion, summoner, target, out War standing);
        if (caller == null) return false;
        // 要收复哪一处，号召时就定下(集结期间圣地可能易手)
        City holyLand = kind == CrusadeHolyLand ? HolyWarCity(religion) : CrusadeCity(religion);
        // 先集结再开战(见 WarMuster)：下面的善后留到真开战那一刻
        void Begun(War war)
        {
            var data = religion.GetOrCreate();
            data.CrusadeCount++;
            data.CrusadeWarId = war.data.id;
            war.SetEmpireWarType(EmpireWarType.神圣, pre: religion.name);
            WarExtension.WarExtraData snapshot = war.GetOrCreate();
            snapshot.crusade_religion_id = religion.data.id;
            snapshot.crusade_kind = kind;
            snapshot.crusade_city_id = holyLand?.data?.id ?? -1L;
            snapshot.crusade_cities = RealmCities(target);
            if (standing == null) WarGoalSystem.Preset(war, WarGoal.割地);
            war.data.name = string.Format(LM.Get("crusade_war_name"), data.CrusadeCount, religion.name);
            string goal = kind switch
            {
                CrusadeHolyLand => string.Format(LM.Get("crusade_kind_holy"), holyLand?.GetCityName() ?? ""),
                CrusadeRescue => LM.Get("crusade_kind_rescue"),
                CrusadeHeretic => LM.Get("crusade_kind_heretic"),
                _ => LM.Get("crusade_kind_infidel")
            };
            string caller_name = PopePerson(religion) is { Alive: true } pope && Papacy(religion) == summoner
                ? string.Format(LM.Get("crusade_caller_pope"), pope.Name)
                : summoner.GetKingdomName();
            TranslateHelper.LogEventMessage(string.Format(LM.Get("crusade_called_history"), caller_name, goal,
                target.GetKingdomName(), religion.name), caller);
            string calledText = string.Format(LM.Get("crusade_called_history"), caller_name, goal, target.GetKingdomName(), religion.name);
            RecordReligion(caller, calledText);
            ReligionChronicle.Record(religion, ReligionChronicle.KindHolyWar, calledText);
            LogService.LogInfo($"[EmpireCraft][圣战] {calledText} 领兵 {caller.GetKingdomName()}{(standing != null ? "(原有之战)" : "")}");
            Rally(religion, war, caller, target);
        }
        if (standing != null)
        {
            Begun(standing);
            return true;
        }
        return WarMuster.Declare(caller, target, EmpireWarType.神圣, WarGoal.割地, after: Begun, gate: WarMuster.Gate.Law, deter: false);
    }

    // 教宗正统高，响应的多(见 PopeLegitimacy)
    private static float PopeBonus(Religion religion) => PopeLegitimacy.Applies(religion)
        ? (PopeLegitimacy.Get(religion) - 50) * PopeLegitimacy.RallyPerPoint : 0f;

    private static bool Barred(Kingdom kingdom) => kingdom.GetEmpire() is { } empire && IsExcommunicated(empire) || FollowsAntipope(kingdom);

    private static float RallyChance(Religion religion, Kingdom kingdom, Kingdom caller, City seat, float popeBonus)
    {
        Empire empire = kingdom.GetEmpire();
        float chance = 0.35f + popeBonus;
        if (empire != null && IsCrowned(empire) && !State(empire).self_crowned) chance += 0.25f;
        // 西方文化、阿拉伯一线(吉哈德)的集结机会多一成
        if (empire != null ? IsWestern(empire) || IsCaliphal(empire)
                : WagesHolyWar(CultureService.GetRealmCulture(kingdom))) chance += 0.1f;
        chance += OrderHostBonus(kingdom, religion);
        // 两位哈里发并立：对立哈里发本国不应圣地哈里发之召，奉对立哈里发的减半(见 IslamicSchismSystem)
        chance *= IslamicSchismSystem.RallyFactor(kingdom, religion, caller);
        if (seat != null && kingdom.capital != null)
            chance -= Vector2.Distance(kingdom.capital.city_center, seat.city_center) / 8f / 20f * 0.05f;
        return chance;
    }

    private static void Rally(Religion religion, War war, Kingdom caller, Kingdom target)
    {
        City seat = caller.capital;
        int joined = 0;
        float popeBonus = PopeBonus(religion);
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (joined >= MaxResponders) break;
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom == caller || kingdom.religion != religion ||
                Realm(kingdom) != kingdom || Realm(kingdom) == Realm(target) || war.hasKingdom(kingdom) ||
                kingdom.isInWarWith(caller)) continue;
            // 手机上亲自理政的君主自己定出不出力(见 PapacySystem.Affairs)，不替他应
            if (Barred(kingdom) || EmpireCraft.Scripts.Terminal.TerminalHost.Governs(kingdom)) continue;
            float chance = RallyChance(religion, kingdom, caller, seat, popeBonus);
            // 骑士团国为圣战而立，必定响应
            if (!IsOrderState(kingdom) && UnityEngine.Random.value >= chance) continue;
            war.joinAttackers(kingdom);
            joined++;
            TranslateHelper.LogEventMessage(string.Format(LM.Get("crusade_join_log"), kingdom.GetKingdomName(),
                target.GetKingdomName()), kingdom);
        }
        // 护教圣战：被讨伐方的同教国家来援(异教之间才有)
        if (!target.hasReligion() || target.religion == religion) return;
        int defenders = 0;
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (defenders >= MaxDefenders) break;
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom == target ||
                kingdom.religion != target.religion || Realm(kingdom) != kingdom || war.hasKingdom(kingdom) ||
                UnityEngine.Random.value >= 0.3f) continue;
            war.joinDefenders(kingdom);
            defenders++;
            TranslateHelper.LogEventMessage(string.Format(LM.Get("crusade_defend_log"), kingdom.GetKingdomName(),
                target.GetKingdomName()), kingdom);
        }
    }

    // 战争结束(WarPatch 在开战目标结算之后调用)：圣地交接、教权与正统
    public static void OnWarEnded(War war, WarWinner winner)
    {
        try
        {
            WarExtension.WarExtraData snapshot = war?.GetOrCreate();
            if (snapshot == null || snapshot.crusade_religion_id < 0) return;
            Religion religion = World.world.religions.get(snapshot.crusade_religion_id);
            if (religion?.data == null) return;
            var data = religion.GetOrCreate();
            data.CrusadeWarId = -1L;
            data.CrusadeCooldownUntil = World.world.getCurWorldTime() + CrusadeCooldownYears * SecondsPerYear;
            (int attackerGain, int defenderGain) = WarGoalSystem.Gains(war);
            // 讨伐异端打完：教随国定
            if (snapshot.crusade_kind == CrusadeHeretic) ReligiousPeace(religion);
            bool won = winner == WarWinner.Attackers || winner == WarWinner.Peace && attackerGain >= defenderGain + 1;
            Kingdom caller = war.main_attacker;
            if (snapshot.crusade_kind == CrusadeHeretic) HeresySystem.OnCrusadeEnded(religion, Realm(war.main_defender), war._list_attackers.ToList(), won);
            if (won)
            {
                AddAuthority(religion, 15f);
                foreach (Kingdom kingdom in war._list_attackers.ToList())
                    if (kingdom?.data != null && !kingdom.isRekt() && kingdom.IsEmpire()) kingdom.GetEmpire()?.AddMandate(25);
                // 收复圣地：圣地交给教廷(流亡的就此还驻，见 PapacySystem.Seats)；没有教廷就先交给号召者。
                // 收复的是圣地以外另记的那处(耶路撒冷)：不交教廷，先归出力最多的同教国(十字军国家)。
                // 骑士团在圣地、异教边地立国要等战后把土地分完(见 OrderCharter)
                City holy = snapshot.crusade_kind == CrusadeHolyLand ? World.world.cities.get(snapshot.crusade_city_id) : null;
                bool see = holy != null && holy == ReligionSphere.HolySite(religion);
                bool vacant = holy != null && (!see || Papacy(religion) == null);
                if (holy?.data != null && !holy.isRekt() && holy.kingdom?.religion != religion)
                {
                    Kingdom receiver = see ? Papacy(religion) : LeadingCrusader(war, religion);
                    receiver ??= caller?.data != null && !caller.isRekt() ? caller : null;
                    if (receiver != null)
                    {
                        holy.joinAnotherKingdom(receiver);
                        holy.setReligion(religion);
                    }
                }
                // 圣战告捷，成立骑士团(驻在领兵国)，再把立国的地许给它
                if (caller?.data != null && !caller.isRekt() && caller.religion == religion) TryFoundOrder(religion, caller);
                GrantCharter(religion, war, snapshot, vacant ? holy : null);
                if (caller?.data != null && !caller.isRekt())
                    RecordReligion(caller, string.Format(LM.Get("crusade_won_history"), war.data.name, religion.name));
                ReligionChronicle.Record(religion, ReligionChronicle.KindHolyWar,
                    string.Format(LM.Get("crusade_won_history"), war.data.name, religion.name));
            }
            else
            {
                AddAuthority(religion, -10f);
                data.CrusadeLosses++;
                if (caller?.data != null && !caller.isRekt())
                    RecordReligion(caller, string.Format(LM.Get("crusade_lost_history"), war.data.name, religion.name));
                ReligionChronicle.Record(religion, ReligionChronicle.KindHolyWar,
                    string.Format(LM.Get("crusade_lost_history"), war.data.name, religion.name));
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][圣战] 结算失败: {exception.Message}");
        }
    }

    // 攻方里奉本宗教、城最多的(教廷除外)
    private static Kingdom LeadingCrusader(War war, Religion religion)
    {
        Kingdom papacy = Papacy(religion), best = null;
        foreach (Kingdom kingdom in war?._list_attackers?.ToList() ?? new List<Kingdom>())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom == papacy || kingdom.religion != religion) continue;
            if (best == null || kingdom.cities.Count > best.cities.Count) best = kingdom;
        }
        return best;
    }

    private static void RecordReligion(Kingdom kingdom, string text)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire != null) empire.RecordHistory(directContent: text, actorId: kingdom.RulerPerson().Id, kingdomId: kingdom.id);
    }
}
