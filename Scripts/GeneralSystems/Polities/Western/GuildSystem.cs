using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 市镇行会(用户 2027-01-01 选定)：领了市政自理以上特许状的市镇，商人行会与手艺行会争市政。
//   · 商人主政，商路多赚；手艺行会主政，作坊多出货，却拦着新技术(科技慢一点)；
//   · 师傅把持行会，学徒的怨气一年年积起来，够了就闹事：市政让步，或者弹压；
//   · 当城主的人家钱多、又供养名家，慢慢把市镇握成自家的：城主由这一家接着当，出钱赞助的也是他；怨气重了会被赶走。
// 数值在 GuildRules.json。每市一年结一次(TownCharterSystem.Yearly)，只在主线程
public static class GuildSystem
{
    private static GuildRules Rules => GuildRules.Config;
    private static float Roll => UnityEngine.Random.value;

    public static GuildState Of(City city) => TownCharterSystem.Of(city)?.guild;

    private static bool Applies(City city) => Rules.enabled && TownCharterSystem.Charter(city) >= MerchantRules.Commune && Merchants.Western(city.kingdom) &&
        TechnologySystem.GetEraTier(CultureService.GetRealmCulture(city.kingdom)) <= Rules.until_era;

    public static void Yearly(City city, TownState town)
    {
        if (!Applies(city))
        {
            town.guild = null;
            return;
        }
        GuildState guild = town.guild ??= new GuildState { merchants = Aim(city) };
        guild.merchants = Rules.Drift(guild.merchants, Rules.Sway(Aim(city), guild.council, guild.unrest), Roll);
        Council(city, guild);
        guild.unrest = Rules.Unrest(guild.unrest, guild.council, guild.ruled);
        if (guild.unrest >= Rules.riot_at && Roll < Rules.riot_chance) Riot(city, guild);
        House(city, guild);
    }

    private static float Aim(City city) => Rules.Target(NavySystem.IsPort(city), TradeLeagueSystem.Of(city) != null, FactorySystem.Count(city));

    private static void Council(City city, GuildState guild)
    {
        int next = Rules.Council(guild.merchants, guild.council);
        if (next == GuildState.None) next = guild.merchants >= 50f ? GuildState.Merchants : GuildState.Crafts;
        if (guild.council == GuildState.None)
        {
            guild.council = next;
            return;
        }
        // 一家握着市镇的时候，谁也夺不走
        if (next == guild.council || guild.ruled || Roll >= Rules.take_chance) return;
        guild.council = next;
        Merchants.Take(city, (long)(Merchants.Cash(city) * (double)Rules.take_cost));
        Merchants.Tell(city.kingdom, "guild_taken_log", city.GetCityName(), Side(next));
    }

    // 学徒闹事：让步要花钱、主政的一边丢几分；弹压只压得住一阵
    private static void Riot(City city, GuildState guild)
    {
        bool yields = Roll < Rules.yield;
        if (yields)
        {
            Merchants.Take(city, (long)(Merchants.Cash(city) * (double)Rules.yield_cost));
            guild.merchants = Math.Max(0f, Math.Min(100f, guild.merchants + (guild.council == GuildState.Merchants ? -Rules.yield_shift : Rules.yield_shift)));
        }
        guild.unrest = Math.Max(0f, guild.unrest - (yields ? Rules.yield_calm : Rules.crush_calm));
        Merchants.Tell(city.kingdom, yields ? "guild_yield_log" : "guild_crush_log", city.GetCityName());
    }

    private static void House(City city, GuildState guild)
    {
        PersonView mayor = city.LeaderPerson();
        SpecificClan clan = guild.house < 0L ? null : SpecificClanManager.Get(guild.house);
        if (guild.ruled)
        {
            if (clan != null && Roll < Rules.Expel(guild.unrest))
            {
                Leave(guild);
                CityLeaders.Vacate(city);
                Merchants.Tell(city.kingdom, "guild_house_out_log", city.GetCityName(), clan.name);
                return;
            }
            // 城主换了外人：这一家还有人就由他接着当
            if (clan == null || mayor.Identity?.specific_clan_id != guild.house && !Install(city, clan)) Leave(guild);
            return;
        }
        if (mayor.Identity is not { specific_clan_id: >= 0L } self)
        {
            Leave(guild);
            return;
        }
        if (guild.house != self.specific_clan_id)
        {
            guild.house = self.specific_clan_id;
            guild.hold = 0f;
        }
        guild.hold = Rules.Hold(guild.hold, Fortune(city), RenaissanceSystem.MasterIn(city) != null);
        if (guild.hold < Rules.house_at || self._specificClan is not { } house) return;
        guild.ruled = true;
        Merchants.Tell(city.kingdom, "guild_house_log", house.name, city.GetCityName(), mayor.Name);
    }

    // 城主家的财力：手里的现钱、家族的产业；商人主政时，市面上的钱有几分经他家的手
    public static long Fortune(City city)
    {
        PersonView mayor = city.LeaderPerson();
        double trade = Of(city)?.council == GuildState.Merchants ? Merchants.Cash(city) * (double)Rules.house_share : 0d;
        return (long)(mayor.Money + GentrySystem.Wealth(mayor.Identity?._specificClan) + trade);
    }

    private static void Leave(GuildState guild)
    {
        guild.house = -1L;
        guild.hold = 0f;
        guild.ruled = false;
    }

    private static bool Install(City city, SpecificClan clan)
    {
        if (CityLeaders.Seat(city) is not { } office) return false;
        PersonalClanIdentity next = clan.SnapshotPeople().ToList().Where(person => person is { is_alive: true, disinherited: false, sex: ActorSex.Male } && person.age >= KinRoster.AdultAge && !ChivalrySystem.Held(person) &&
                !EmpireCraftKingdomBehCheckHeir.InJail(person) && !KingdomRulers.IsRuler(PersonView.Of(person)) && PersonView.Of(person).Kingdom == city.kingdom &&
                CityLeaders.CityOf(PersonView.Of(person)) == null && office.Accepts(PersonView.Of(person)))
            .OrderByDescending(person => PersonView.Of(person).Money).ThenBy(person => person.id).FirstOrDefault();
        if (next == null) return false;
        CityLeaders.Vacate(city);
        office.SetPerson(PersonView.Of(next));
        return city.LeaderPerson().Identity?.id == next.id;
    }

    #region 效用

    private static bool Led(City city, int side) => Rules.enabled && Of(city) is { } guild && guild.council == side;

    // 商路(TradeRouteSystem)、作坊出货(FactorySystem)、科技(TechnologySystem，按手艺行会主政的城占几成)、稳定(LateDynasty)
    public static float TradeFactor(City city) => Led(city, GuildState.Merchants) ? Rules.trade : 1f;
    public static float OutputFactor(City city) => Led(city, GuildState.Crafts) ? Rules.craft_output : 1f;
    public static float ResearchLoss(List<City> cities) => cities == null || cities.Count == 0 ? 0f : Rules.craft_research * cities.Count(city => Led(city, GuildState.Crafts)) / cities.Count;
    public static float StabilityLoss(City city) => Rules.enabled && Of(city) is { } guild && guild.unrest > Rules.riot_at * 0.5f ? Rules.stability * guild.unrest / 100f : 0f;

    // 握着市镇的人家：市里的赞助由他出(RenaissanceSystem.Patron)
    public static bool Ruled(City city) => Rules.enabled && Of(city) is { ruled: true };

    #endregion

    private static string Side(int council) => LM.Get("guild_side_" + council);

    public static IEnumerable<string> Lines(City city)
    {
        if (!Rules.enabled || Of(city) is not { } guild) yield break;
        if (guild.ruled && SpecificClanManager.Get(guild.house) is { } clan) yield return string.Format(LM.Get("guild_text_house"), clan.name);
        yield return string.Format(LM.Get("guild_text"), Side(guild.council), (int)Math.Round(guild.merchants), (int)Math.Round(100f - guild.merchants));
        yield return string.Format(LM.Get("guild_text_unrest"), (int)Math.Round(guild.unrest));
    }
}
