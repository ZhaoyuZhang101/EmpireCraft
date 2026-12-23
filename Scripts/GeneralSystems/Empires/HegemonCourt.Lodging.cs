using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局里天子住在哪(用户 2026-12-18 "不分割城, 直接让天子坐镇自己的首都")：
//   · 有人挟制天子：不割城，天子沿路去权臣的都城(见 HegemonCourt.Journey)，到了就住下。那座城仍是权臣的军府，不算朝廷的版图；
//   · 朝廷自己的城丢光了也不亡：天子寄居诸镇，中央不换人(见 Lodged)。当权的没了，去投走得到的、近而强的一镇；
//     同一个天下的别镇都没了才散伙，那时才是亡国；
//   · 还都(同日 "天子权威高的时候权臣若有额外的城或者打回法理首都了还是可以让出去的")：天子威望够高，
//     权臣手里有法理首都的让出它，没有的让出一座多余的城；朝廷本来就有城的直接回去。还都以后权臣照旧当权
public static partial class HegemonCourt
{
    // 朝廷一座城都没有、寄在诸镇里。读档途中也问，只看城数与文化，不取政体
    public static bool Lodged(Empire empire)
    {
        // 义帝的朝廷一直寄居盟主那里(见 RighteousEmperor)
        bool righteous = RighteousEmperor.Active(empire);
        if (!righteous && !Active(empire)) return false;
        Kingdom core = empire.CoreKingdom;
        if (!Alive(core) || core.cities?.Count > 0) return false;
        if (righteous) return RighteousEmperor.Hosted(empire);
        foreach (Kingdom member in empire.kingdoms_list)
            if (member != core && Hosts(empire, member)) return true;
        return false;
    }

    // 接得了天子的：有城，又同在一个天下。海外、塞外的属国接不了(长跑里大唐皇帝出居过瓦朗加尔)
    private static bool Hosts(Empire empire, Kingdom member)
    {
        if (!Alive(member) || !(member.cities?.Count > 0)) return false;
        // 只看记着的文化，读档途中还没记上的不拦
        string theirs = member.GetOrCreate().realm_culture, ours = empire.CoreKingdom.GetOrCreate().realm_culture;
        return string.IsNullOrEmpty(theirs) || string.IsNullOrEmpty(ours) || CultureService.SameKin(theirs, ours);
    }

    public static bool IsLodgedCourt(Kingdom kingdom) =>
        Alive(kingdom) && !(kingdom.cities?.Count > 0) && kingdom.GetEmpire() is Empire empire && empire.CoreKingdom == kingdom && Lodged(empire);

    // 天子该住的城：被挟制的住权臣都城；出奔的去投奔那一镇的都城；奉还旧都的、没人挟制的住自己的都城。不在时局里就是都城。
    // 眼下人在哪见 CourtCity
    public static City SeatOf(Empire empire)
    {
        if (RighteousEmperor.Active(empire)) return RighteousEmperor.SeatOf(empire);
        Kingdom core = empire?.CoreKingdom;
        City own = Usable(core?.capital) && core.capital.kingdom == core ? core.capital : null;
        if (!Active(empire)) return own ?? core?.capital;
        if (Seized(empire) && !(empire.data.hegemon_restored && own != null))
        {
            Kingdom holder = World.world?.kingdoms?.get(empire.data.hegemon_kingdom_id);
            if (Alive(holder) && holder.GetEmpire() == empire && Usable(holder.capital)) return holder.capital;
        }
        if (HostOf(empire) is Kingdom host && Usable(host.capital)) return host.capital;
        return own ?? empire.kingdoms_list.Where(member => Hosts(empire, member) && Usable(member.capital))
            .OrderByDescending(member => member.cities.Count).FirstOrDefault()?.capital;
    }

    // 天子住在自己都城以外
    public static bool Displaced(Empire empire) =>
        Active(empire) && SeatOf(empire) is City seat && seat.kingdom != empire.CoreKingdom;

    private static bool Usable(City city) => city?.data != null && !city.isRekt();

    // 朝廷没了城又没人挟制：天子去投走得到的一镇，近而强的在先；一家都走不到(隔海)的，挑直线近而强的，照样一块块过去。
    // 已在他城里的当场归他。没有能接的返回 false
    private static bool Shelter(Empire empire)
    {
        if (!Lodged(empire) || Held(empire) || HostOf(empire) != null) return true;
        var choices = Blocs(empire).Where(entry => Hosts(empire, entry.seat)).ToList();
        if (choices.Count == 0) return false;
        TileZone at = Whereabouts(empire);
        City place = CourtCity(empire);
        Kingdom host = choices.FirstOrDefault(entry => place != null && entry.bloc.Contains(place.kingdom)).seat ?? Refuge(empire, choices) ??
                       choices.OrderByDescending(entry => Rules.Reach(entry.power,
                           Rules.JourneyMonths(CorpsSystem.ZoneDistance(at, entry.seat.capital.getTile()?.zone) * Rules.RoughZone))).First().seat;
        PersonView ruler = host.RulerPerson();
        if (place?.kingdom == host) Seize(empire, host, Rules.authority_enter);
        else Fly(empire, host, -1L);
        Say(empire, ruler, host, "hegemon_shelter_history", true, empire.EmperorPerson.Name, host.capital.GetCityName(), ruler.Name);
        return true;
    }

    // 奉天子还都。一年问一回；权臣自己只剩一座城的不让
    private static bool Restore(Empire empire, Kingdom holder)
    {
        EmpireData data = empire.data;
        if (data.hegemon_restored || data.hegemon_throne < Rules.restore_throne || UnityEngine.Random.value >= Rules.restore_chance) return false;
        Kingdom core = empire.CoreKingdom;
        EmpireCore realm = EmpireCoreManager.Get(empire);
        City lawful = realm?.GetSeatedCapital(), seat;
        List<Kingdom> ours = Bloc(empire, holder);
        bool Spare(City city) => Usable(city) && city.kingdom != core && ours.Contains(city.kingdom) &&
                                 city.kingdom.cities.Count > 1 && city != holder.capital && !(city.GetOrCreate().OccupiedStatus?.Count > 0);
        if (Usable(lawful) && lawful.kingdom == core) seat = lawful;
        else if (Spare(lawful)) seat = lawful;
        else if (core.cities.Count > 0 && Usable(core.capital) && (realm == null || core.capital.GetEmpireCore() == realm)) seat = core.capital;
        else
            // 多余的城：属镇的都城不拿，离权臣都城近的先让
            seat = ours.SelectMany(member => member.cities.Where(city => city != member.capital)).Where(Spare)
                .OrderBy(city => (city.city_center - holder.capital.city_center).sqrMagnitude).FirstOrDefault()
                   // 权臣让不出城、朝廷只剩法理以外的远地：也只好住那里
                   ?? (core.cities.Count > 0 && Usable(core.capital) ? core.capital : null);
        if (seat == null) return false;
        bool ceded = seat.kingdom != core;
        if (ceded) seat.joinAnotherKingdom(core);
        if (seat.kingdom != core) return false;
        if (core.capital != seat) core.setCapital(seat);
        data.hegemon_restored = true;
        AddAuthority(empire, Rules.restore_authority);
        Escort(empire);
        World.world.zone_calculator?.dirtyAndClear();
        Say(empire, holder.RulerPerson(), holder, ceded ? "hegemon_restore_cede_history" : "hegemon_restore_history", true,
            holder.RulerPerson().Name, empire.EmperorPerson.Name, seat.GetCityName());
        return true;
    }

    // 朝廷没有城就打不了头阵：帝号之争由挟制天子的那一镇(没有就最强的一镇)出面
    public static Kingdom Frontman(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Lodged(empire)) return core;
        return SeatOf(empire)?.kingdom ?? core;
    }

    // 另立宗室的镇不割城(见 EmpirePartitionSystem.RaiseRoyal)：立国要借一座城，立好了当场还回去，新朝廷寄在拥立者都城。
    // 还回去以后新朝廷没有城，先记成霸府时局，不然下一刻就当没了领土解散
    internal static void ReturnSeat(Empire twin, Kingdom patron, City seat, City capital)
    {
        if (twin != null)
        {
            twin.data.warlord_era_at = twin.data.hegemon_year_at = World.world.getCurWorldTime();
            twin.data.hegemon_kingdom_id = patron.id;
            // 宗室就在拥立者那里登基，不走路
            twin.data.hegemon_seat_city = Usable(capital) ? capital.data.id : -1L;
        }
        if (!Alive(patron)) return;
        if (Usable(seat) && seat.kingdom != patron) seat.joinAnotherKingdom(patron);
        if (Usable(capital) && capital.kingdom == patron && patron.capital != capital) patron.setCapital(capital);
        // 没立成：城还回去就完了
        if (twin == null) return;
        if (twin.CoreKingdom.cities.Count == 0)
        {
            twin.CoreKingdom.setCapital(null);
            // 立国时随那座借来的城带来的王国法理也还回去，不然那一镇以后无法理可封
            if (twin.CoreKingdom.GetMainTitle() is { } borrowed && borrowed == seat.GetTitle()) twin.CoreKingdom.RemoveMainTitle();
        }
        Escort(twin);
    }
}
