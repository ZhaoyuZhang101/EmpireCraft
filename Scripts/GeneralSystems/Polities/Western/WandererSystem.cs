using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 蛮族迁徙与同盟军(用户 2026-12-30 选"先做蛮族迁徙"；数值见 WandererRules.json)：
//   · 大帝国境外的部族年年熬着：被强邻压、挨着游牧、荒年、帝国自己乱了，熬得更快；熬不住就举族往帝国边上走；
//   · 到了边境，帝国缺兵就收下：给一座边城、年年发饷，它替帝国出兵(封臣随征)，是为同盟军；不收就硬闯，闯进来的自成一国；
//   · 旧地留一支，照旧过日子，过些年还会再走；
//   · 欠饷、要地不给、帝国内乱都积怨；坐大了或帝国正乱着就翻脸：乱着的当场自立，不乱的起兵；
//   · 落脚几代以后随了当地的教、当地文化。
// 走路、搬家与游牧西迁共用(见 NomadCampSystem.Migration)。只在主线程；各族错开月份做
public static class WandererSystem
{
    private const string LogTag = "[EmpireCraft][蛮族迁徙]";

    public static WandererWorld Book { get; private set; } = new();
    public static WandererRules Rules => WandererRules.Config;
    private static double Now => World.world.getCurWorldTime();

    public static void Load(WandererWorld saved)
    {
        Book = saved ?? new WandererWorld();
        Book.peoples ??= new Dictionary<long, WandererPeople>();
        foreach (KeyValuePair<long, WandererPeople> pair in Book.peoples.ToList())
            if (pair.Value == null || pair.Value.state == WandererPeople.March && pair.Value.march?.trek == null) Book.peoples.Remove(pair.Key);
    }

    public static WandererWorld Save() => Book;
    public static void ResetWorldState() => Book = new WandererWorld();

    // 走在路上的各族(地图上画车队用)
    public static IEnumerable<NomadCamp> Marches => Rules.enabled ? Book.peoples.Values.Where(people => people.state == WandererPeople.March).Select(people => people.march) : Enumerable.Empty<NomadCamp>();

    // 这一国是谁的同盟军；不是返回 null
    public static WandererPeople Federate(Kingdom kingdom) =>
        kingdom?.data != null && Book.peoples.TryGetValue(kingdom.id, out WandererPeople people) && people.state == WandererPeople.Federate ? people : null;

    public static bool Hosts(Kingdom lord, Kingdom subject) => lord != null && Federate(subject)?.host_id == lord.id;

    // 国家总览里"宗主"一栏的附注
    public static string Note(Kingdom kingdom) => Federate(kingdom) is not { } people ? null
        : people.unpaid > 0 ? string.Format(LM.Get("wander_note_unpaid"), people.unpaid)
        : LM.Get(people.grudge >= Rules.rise_grudge * 0.6f ? "wander_note_restless" : "wander_note_loyal");

    #region 每月

    public static void Monthly()
    {
        if (!Rules.enabled || World.world == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        int month = Date.getCurrentMonth();
        foreach (long id in Book.peoples.Where(pair => Merchants.Realm(pair.Key) == null).Select(pair => pair.Key).ToList()) Book.peoples.Remove(id);
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Merchants.Alive(kingdom) || kingdom.capital == null) continue;
            Book.peoples.TryGetValue(kingdom.id, out WandererPeople people);
            bool due = (kingdom.id + month) % 12 == 0;
            if (people?.state != WandererPeople.March && !due) continue;
            try
            {
                if (people == null || people.state == WandererPeople.Home) Endure(kingdom, people);
                else if (people.state == WandererPeople.March) Walk(kingdom, people);
                else Yearly(kingdom, people);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{LogTag} {kingdom.GetKingdomName()} 结算失败: {exception}");
            }
        }
    }

    #endregion

    #region 动身

    // 帝国核心：文化在名单上、还没封建化、城够多
    private static Kingdom HostOf(City city)
    {
        if (city?.kingdom?.GetEmpire() is not { } empire || empire.IsArchived() || empire.CoreKingdom is not { } core || !Merchants.Alive(core)) return null;
        return Rules.Hosts(CultureService.GetRealmCulture(core)) && !FeudalVassalService.UsesFeudalVassals(core) && Size(core) >= Rules.host_cities ? core : null;
    }

    private static int Size(Kingdom host) => host.GetEmpire()?.kingdoms_list.Where(Merchants.Alive).Sum(member => member.cities.Count) ?? host.cities.Count;

    // 帝国自己顾不过来：打内战，或正为存亡而战
    private static bool Crisis(Kingdom host) => NomadSouth.InCivilWar(host.GetEmpire()) || WarGoalSystem.FightingForSurvival(host);

    private static bool Wanders(Kingdom kingdom)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        return Rules.Wanders(culture) && kingdom.cities.Count <= Rules.cities_most && !kingdom.IsInEmpire() && kingdom.HasRulerPerson() &&
               FeudalVassalService.GetOverlord(kingdom) == null && !kingdom.HasTakenAlliance() && !FeudalVassalService.UsesFeudalVassals(kingdom) &&
               !Compatibility.AncientWarfareCompatibility.Owns(kingdom);
    }

    private static void Endure(Kingdom kingdom, WandererPeople people)
    {
        if (!Wanders(kingdom))
        {
            Book.peoples.Remove(kingdom.id);
            return;
        }
        if (kingdom.capital.getTile()?.zone is not { } home || Near(home, out Kingdom nearest) == null) return;
        if (people == null) Book.peoples[kingdom.id] = people = new WandererPeople { kingdom_id = kingdom.id };
        double ours = Math.Max(1d, WarSituation.Power(kingdom)), strongest = 0d;
        bool nomad = false;
        Kingdom rival = null;
        foreach (Kingdom other in Neighbours(kingdom))
        {
            double might = WarSituation.Power(other);
            if (NomadRaidSystem.IsNomad(other) && might >= ours) nomad = true;
            if (other == nearest || might <= strongest) continue;
            strongest = might;
            rival = other;
        }
        WorldAgeAsset age = World.world_era;
        bool hard = age != null && SteppeRules.HardEra(age.flag_winter, age.flag_crops_grow);
        people.strain = Rules.Strain(people.strain, (float)(strongest / ours), nomad, hard, Crisis(nearest));
        float since = people.moved_at < 0d || Now < people.moved_at ? float.MaxValue : Date.getYearsSince(people.moved_at);
        int marching = Book.peoples.Values.Count(other => other.state == WandererPeople.March);
        if (!Rules.Leaves(people.strain, kingdom.cities.Count, since, marching, UnityEngine.Random.value) || Merchants.Fighting(kingdom) ||
            DiplomacyLaws.WarBlocked || SecessionGate.Forbids()) return;
        if (Aim(kingdom, home, rival) is not { } march) return;
        people.march = march;
        people.state = WandererPeople.March;
        people.culture = CultureService.GetRealmCulture(kingdom);
        City goal = Merchants.CityOf(march.trek.city_id);
        Tell(kingdom, "wander_leave_log", kingdom.GetKingdomName(), HostOf(goal).GetKingdomName(), goal.GetCityName());
        LogService.LogInfo($"{LogTag} {kingdom.GetKingdomName()} 动身：熬 {people.strain:0.0}，强邻 {rival?.GetKingdomName() ?? "无"}，{march.trek.men:0} 人，{march.path.Count} 块");
    }

    private static IEnumerable<Kingdom> Neighbours(Kingdom kingdom) => kingdom.cities.Where(city => city?.neighbours_kingdoms != null)
        .SelectMany(city => city.neighbours_kingdoms).Select(FrontSystem.Realm).Where(other => Merchants.Alive(other) && other != kingdom).Distinct();

    // 够得着的去处里最近的一座城
    private static City Near(TileZone home, out Kingdom host)
    {
        host = null;
        City near = null;
        float best = Rules.reach;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.getTile()?.zone is not { } heart) continue;
            float far = NomadCampSystem.Far(home, heart);
            if (far >= best || HostOf(city) is not { } core) continue;
            best = far;
            near = city;
            host = core;
        }
        return near;
    }

    // 边上的城：不是谁的都城，那一国还有别的城，挨着帝国以外的人
    private static bool Border(City city, Kingdom host) => city != city.kingdom.capital && city.kingdom.cities.Count > 2 &&
        city.neighbours_kingdoms?.Any(other => other != null && other.GetEmpire() != host.GetEmpire()) == true;

    // 挑去哪座边城、定路；没有去处返回 null
    private static NomadCamp Aim(Kingdom kingdom, TileZone home, Kingdom rival)
    {
        NomadCampSystem.Flood(home, Rules.reach, zone => rival != null && zone.city?.kingdom is { } lord && FrontSystem.Realm(lord) == rival,
            out Dictionary<TileZone, int> far, out Dictionary<TileZone, TileZone> came);
        City best = null;
        float score = float.MaxValue;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.getTile()?.zone is not { } heart || !far.TryGetValue(heart, out int steps) || steps >= score ||
                HostOf(city) is not { } host || !Border(city, host) || Bound(city)) continue;
            // 守军多的，情愿多走几步绕开
            float cost = steps + Mathf.Min(20f, PirateSystem.TroopsAt(city.kingdom, city) / 50f);
            if (cost >= score) continue;
            score = cost;
            best = city;
        }
        if (best == null) return null;
        TileZone goal = best.getTile().zone;
        float men = CorpsSystem.Strength(kingdom) * Rules.men_share;
        return new NomadCamp
        {
            kingdom_id = kingdom.id, zone = home.id, path = NomadCampSystem.Route(came, goal), at_time = Now,
            trek = new NomadTrek { city_id = best.data.id, zone_id = goal.id, men = men, speed = Rules.speed, rival_id = rival?.id ?? -1L }
        };
    }

    // 已有别的一族朝这座城走
    private static bool Bound(City city) => Book.peoples.Values.Any(people => people.state == WandererPeople.March && people.march.trek.city_id == city.data.id);

    #endregion

    #region 路上与到达

    private static void Walk(Kingdom kingdom, WandererPeople people)
    {
        NomadCamp march = people.march;
        if (!NomadCampSystem.Advance(march)) return;
        City seat = Merchants.CityOf(march.trek.city_id);
        Kingdom host = HostOf(seat);
        // 去处已经不在、易了主：就地另找一处，几回都没有就折回；本国已经有了主的不走了
        if (host == null || !Border(seat, host) || !Wanders(kingdom))
        {
            int tries = march.trek.tries + 1;
            if (tries < Rules.tries && Wanders(kingdom) && CorpsSystem.ZoneById(march.zone) is { } here && Aim(kingdom, here, Merchants.Realm(march.trek.rival_id)) is { } next)
            {
                next.trek.tries = tries;
                people.march = next;
                return;
            }
            Return(kingdom, people, "wander_back_log");
            return;
        }
        List<Kingdom> bands = Bands(host).ToList();
        bool need = Merchants.Fighting(host);
        float crowd = bands.Sum(band => band.cities.Count) / (float)Math.Max(1, Size(host));
        if (!DiplomacyLaws.VassalLawForbids(host, kingdom) && Rules.Admits(need, crowd, bands.Count, UnityEngine.Random.value))
        {
            Settle(kingdom, people, seat);
            if (!FeudalVassalService.ForceBind(host, kingdom))
            {
                people.state = WandererPeople.Free;
                LogService.LogWarning($"{LogTag} {kingdom.GetKingdomName()} 没能立为 {host.GetKingdomName()} 的同盟军");
                return;
            }
            people.state = WandererPeople.Federate;
            people.host_id = host.id;
            people.asked_at = Now;
            people.grudge = 0f;
            people.unpaid = 0;
            Pay(host, kingdom);
            Tell(kingdom, "wander_admit_log", host.GetKingdomName(), kingdom.GetKingdomName(), seat.GetCityName());
            return;
        }
        float guard = PirateSystem.TroopsAt(seat.kingdom, seat);
        if (WarGate.CanDeclare(kingdom, host, raid: true) && UnityEngine.Random.value < Rules.Odds(march.trek.men, guard))
        {
            Settle(kingdom, people, seat);
            people.state = WandererPeople.Free;
            people.host_id = -1L;
            Tell(kingdom, "wander_force_log", host.GetKingdomName(), kingdom.GetKingdomName(), seat.GetCityName());
            return;
        }
        foreach (CorpsData corps in CorpsSystem.Of(kingdom).ToList()) CorpsSystem.Casualties(corps, corps.strength * Rules.force_loss);
        Return(kingdom, people, "wander_repelled_log", host.GetKingdomName(), seat.GetCityName());
    }

    private static void Return(Kingdom kingdom, WandererPeople people, string key, params object[] args)
    {
        people.state = WandererPeople.Home;
        people.march = null;
        people.strain = 0f;
        people.moved_at = Now;
        Tell(kingdom, key, new object[] { kingdom.GetKingdomName() }.Concat(args).ToArray());
    }

    // 落脚：都城、人、军队搬过来；旧地留一支自己过
    private static void Settle(Kingdom kingdom, WandererPeople people, City seat)
    {
        string name = kingdom.GetKingdomName();
        List<City> old = kingdom.cities.Where(Merchants.Alive).ToList();
        AdministrativeControlSystem.MarkConquered(seat, kingdom);
        seat.joinAnotherKingdom(kingdom, true);
        if (!DirectCapital.Settle(kingdom, null, seat)) kingdom.setCapital(seat);
        foreach (City city in old) NomadCampSystem.Carry(city, seat, Rules.people_share, Rules.people_share);
        NomadCampSystem.MoveCorps(kingdom, seat);
        // 旧地：头一座自立一支，其余归它
        Kingdom kin = old.Count > 0 && KingdomFounding.Available(old[0]) ? SecessionGate.Sanctioned(() => KingdomFounding.Found(old[0], default)) : null;
        if (kin?.data != null && kin != kingdom)
        {
            CultureService.SetRealmCulture(kin, people.culture, updatePoliticalSystem: true);
            foreach (City city in old.Skip(1)) city.joinAnotherKingdom(kin);
            // 同出一族，按方位分开叫(东哥特、西哥特)
            if (RealmNameRules.Direction4(seat.city_center.x, seat.city_center.y, old[0].city_center.x, old[0].city_center.y) is { } side)
                kin.SetCustomCountryName(string.Format(LM.Get("wander_kin_name"), LM.Get(side), name));
            Book.peoples[kin.id] = new WandererPeople { kingdom_id = kin.id, moved_at = Now };
        }
        // 人走名随，不改叫新地方的名字
        if (string.IsNullOrEmpty(kingdom.GetCustomCountryName())) kingdom.SetCustomCountryName(name);
        people.march = null;
        people.strain = 0f;
        people.moved_at = people.settled_at = Now;
        LogService.LogInfo($"{LogTag} {name} 落脚 {seat.GetCityName()}，今有 {kingdom.cities.Count} 城，旧地 {(kin?.data == null ? "没留人" : "留下 " + kin.GetKingdomName())}");
    }

    #endregion

    #region 同盟军

    private static IEnumerable<Kingdom> Bands(Kingdom host) => Book.peoples.Values.Where(people => people.state == WandererPeople.Federate && people.host_id == host.id)
        .Select(people => Merchants.Realm(people.kingdom_id)).Where(kingdom => kingdom != null);

    private static bool Pay(Kingdom host, Kingdom kingdom)
    {
        int pay = Rules.Pay(host.GetMoney());
        if (host.GetMoney() < pay) return false;
        host.SubMoney(pay, TreasuryCategory.Diplomacy);
        kingdom.AddMoney(pay, TreasuryCategory.Diplomacy);
        return true;
    }

    private static void Yearly(Kingdom kingdom, WandererPeople people)
    {
        if (people.state == WandererPeople.Federate) Serve(kingdom, people);
        float years = Now < people.settled_at ? 0f : Date.getYearsSince(people.settled_at);
        if (!SettledFolk.Blend(kingdom, people.culture, () => Rules.Converts(years, UnityEngine.Random.value), () => Rules.Blends(years, UnityEngine.Random.value), out string local)) return;
        if (local != null) Tell(kingdom, "wander_blend_log", kingdom.GetKingdomName(), local.GetCultureTranslate());
        // 随了当地：自立的到此为止；同盟军照旧是同盟军，只认新的文化
        if (people.state == WandererPeople.Free) Book.peoples.Remove(kingdom.id);
        else people.culture = CultureService.GetRealmCulture(kingdom);
    }

    private static void Serve(Kingdom kingdom, WandererPeople people)
    {
        Kingdom host = Merchants.Realm(people.host_id);
        // 宿主亡了、另投了别家、打赢了独立：从此自成一国
        if (host == null || FeudalVassalService.GetOverlord(kingdom) != host)
        {
            Leave(kingdom, people);
            Tell(kingdom, "wander_orphan_log", kingdom.GetKingdomName());
            return;
        }
        if (kingdom.isInWarWith(host)) return;
        bool crisis = Crisis(host), need = Merchants.Fighting(host), paid = Pay(host, kingdom);
        people.unpaid = paid ? 0 : people.unpaid + 1;
        people.grudge = Rules.Grudge(people.grudge, paid, crisis);
        if (people.unpaid == 1) Tell(kingdom, "wander_unpaid_log", host.GetKingdomName(), kingdom.GetKingdomName());
        if (Date.getYearsSince(people.asked_at) >= Rules.ask_years) Ask(kingdom, people, host, need);
        float ratio = (float)(WarSituation.Power(kingdom) / Math.Max(1d, WarSituation.Power(host)));
        if (!Rules.Rises(people.grudge, ratio, crisis, UnityEngine.Random.value) || SecessionGate.Forbids()) return;
        if (crisis)
        {
            FeudalVassalService.Break(kingdom);
            Leave(kingdom, people);
            Tell(kingdom, "wander_free_log", kingdom.GetKingdomName(), host.GetKingdomName());
        }
        else if (!DiplomacyLaws.WarBlocked && !Merchants.Fighting(kingdom) && VassalLoyalty.Rise(kingdom, host)?.data != null)
        {
            people.grudge = 0f;
            Tell(kingdom, "wander_rise_log", kingdom.GetKingdomName(), host.GetKingdomName());
        }
    }

    private static void Leave(Kingdom kingdom, WandererPeople people)
    {
        people.state = WandererPeople.Free;
        people.host_id = -1L;
        people.grudge = 0f;
        people.unpaid = 0;
    }

    // 要地：挨着的、不是谁都城的城里挑守军最少的给一座
    private static void Ask(Kingdom kingdom, WandererPeople people, Kingdom host, bool need)
    {
        people.asked_at = Now;
        City land = kingdom.cities.SelectMany(city => city.neighbours_cities ?? Enumerable.Empty<City>())
            .Where(city => Merchants.Alive(city) && city.kingdom != kingdom && city.kingdom.GetEmpire() == host.GetEmpire() && city != city.kingdom.capital && city.kingdom.cities.Count > 2)
            .Distinct().OrderBy(city => PirateSystem.TroopsAt(city.kingdom, city)).FirstOrDefault();
        if (land == null || kingdom.cities.Count >= Rules.cities_cap) return;
        if (Rules.Grants(need, kingdom.cities.Count, UnityEngine.Random.value))
        {
            land.joinAnotherKingdom(kingdom);
            people.grudge = Math.Max(0f, people.grudge - Rules.grudge_refused);
            Tell(kingdom, "wander_grant_log", host.GetKingdomName(), land.GetCityName(), kingdom.GetKingdomName());
            return;
        }
        people.grudge += Rules.grudge_refused;
        Tell(kingdom, "wander_refuse_log", kingdom.GetKingdomName(), host.GetKingdomName());
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"{LogTag} {text}");
    }
}
