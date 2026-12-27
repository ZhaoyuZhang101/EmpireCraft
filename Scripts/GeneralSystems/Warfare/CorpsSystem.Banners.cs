using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大伯爵带自己的旗号出征(谁成军、何时回家见 FeudalService)：在国王名下是一支军，order_id 记自己的军号——自备口粮军饷、不随本国动员与复员，
// 各处照骑士团的军跳过。兵从他手里的城出，统领是伯爵本人；期满掉头回本领，到家解散，人回各自的城
public static partial class CorpsSystem
{
    // 收兵回家的任务名
    public const string Homeward = "homeward";

    public static bool IsBanner(CorpsData corps) => corps != null && corps.banner_city_id >= 0L;

    public static CorpsData BannerOf(Kingdom kingdom, long seat) => kingdom?.data == null ? null : Of(kingdom).Find(corps => corps.banner_city_id == seat);

    // 他本人带兵：在世、成年，不是国王、不在牢里
    private static bool Leads(PersonView lord) => lord.Alive && lord.Identity != null && lord.Adult && !lord.IsKing && !OutOfCommand(lord);

    public static bool CanBanner(City seat) => seat?.data != null && Leads(seat.LeaderPerson());

    // 这人是不是在统自己那支军(城主平时不掌兵，见 KeepsCommand)
    private static bool OwnBanner(CorpsData corps, PersonView person) =>
        IsBanner(corps) && World.world.cities.get(corps.banner_city_id) is { } seat && seat.data != null && seat.LeaderPerson().Identity == person.Identity;

    // 在带自己的旗号出征：仍是城主
    public static bool LeadsOwnBanner(PersonView person) => CorpsOf(person) is { } corps && OwnBanner(corps, person);

    private static PersonView BannerLord(CorpsData corps)
    {
        PersonView lord = World.world.cities.get(corps.banner_city_id).LeaderPerson();
        return Leads(lord) && !IsGeneral(lord) ? lord : default;
    }

    // 召集一家：men 是各城各出多少人。已经有军在外的(没走到家又征)掉头补上
    internal static CorpsData RaiseBanner(Kingdom kingdom, City seat, long house, IReadOnlyList<(City city, float men)> men)
    {
        CorpsData corps = BannerOf(kingdom, seat.id);
        bool fresh = corps == null;
        if (fresh)
        {
            long id = HelperFunc.OverallHelperFunc.IdGenerator.NextId();
            corps = new CorpsData
            {
                id = id, order_id = id, banner_city_id = seat.id, banner_house = house, serial = NextSerial(kingdom), kingdom_id = kingdom.id,
                home_city_id = seat.id, post = (int)CityPopulationSystem.PostOf(seat, CityPopulationSystem.DoctrineOf(kingdom)),
                zone_id = seat.getTile()?.zone?.id ?? -1, raised_at = World.world.getCurWorldTime()
            };
        }
        float want = men.Sum(entry => entry.men) - corps.strength, share = want / Mathf.Max(1f, men.Sum(entry => entry.men));
        if (want > 0f)
            foreach ((City city, float full) in men)
                corps.strength += Muster(city, corps.population, full * share);
        if (corps.strength < 1f) return null;
        corps.full = corps.strength;
        corps.legions = Mathf.Max(1, Mathf.RoundToInt(corps.strength / CityPopulationSystem.PeoplePerLegion));
        corps.task = "reserve";
        if (fresh)
        {
            Of(kingdom).Add(corps);
            AssignGeneral(kingdom, corps, seat.LeaderPerson());
        }
        RebuildIndex();
        return corps;
    }

    // 掉头回本领。返回到没到家(走太久的也算)
    internal static bool SendHome(CorpsData corps, City seat, int most)
    {
        if (corps.task != Homeward)
        {
            FrontSystem.LeaveEngagement(corps);
            corps.homeward_months = 0;
            corps.task = Homeward;
        }
        corps.sector_city_id = -1L;
        corps.target_zone_id = seat.getTile()?.zone?.id ?? corps.zone_id;
        // 被围住的走不了
        if (corps.pocket_months > 0) return false;
        return !corps.embarked && Zone(corps)?.city == seat || ++corps.homeward_months > most;
    }

    internal static void DisbandBanner(Kingdom kingdom, CorpsData corps)
    {
        FrontSystem.LeaveEngagement(corps);
        Disband(kingdom, corps);
        RebuildIndex();
    }

    // 城丢了、换了主：伯爵本人还在城里的，兵跟他走；不然就是国王的兵了
    internal static void SettleBanner(Kingdom kingdom, CorpsData corps, City seat)
    {
        Kingdom next = seat?.data == null || seat.isRekt() ? null : seat.kingdom;
        if (next?.data != null && next != kingdom && !next.wild && GeneralView(corps) is { Alive: true } lord && lord.Identity == seat.LeaderPerson().Identity)
        {
            RemoveGeneral(corps);
            ReleaseNamed(corps);
            Transfer(corps, kingdom, next, seat);
            return;
        }
        Unbanner(corps);
        corps.task = "reserve";
        if (kingdom.capital != null) corps.home_city_id = kingdom.capital.id;
        FormationSystem.Ensure(kingdom, corps);
        RebuildIndex();
    }

    // 不再是哪家的旗号
    private static void Unbanner(CorpsData corps)
    {
        if (!IsBanner(corps)) return;
        corps.banner_city_id = corps.banner_house = corps.order_id = -1L;
        corps.homeward_months = 0;
    }

    private static string BannerName(CorpsData corps) =>
        string.Format(LM.Get("corps_name_banner"), World.world?.cities?.get(corps.banner_city_id)?.GetCityName() ?? "");
}
