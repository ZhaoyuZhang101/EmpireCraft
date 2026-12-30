using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 列强均势(用户 2026-12-28 选定；数值见 PowerBalanceRules.json)。火药时代起、进现代以前的西方诸国：
//   · 席位：国力最强的几家是列强；
//   · 独大：一家压过其余各席，各席结盟相制(并进反霸同盟，见 WesternRealm.YearlyInfamy)，它不再独大就散；
//   · 和会：几家列强打完一场大战，战败的吐出新近夺来的城，独大的那家还要割出边地立缓冲国，各席若干年互不开战(雄主不理会)；
//   · 瓜分：几家列强围着的弱国，没有谁独吞，各取挨着自己的城，剩得不多时一回分完。
// 近代国家之间另有世界格局(见 WorldOrderSystem)
public static class PowerBalance
{
    public static PowerBalanceData Book { get; private set; } = new();
    // 正在分城、划界：不记恶名(见 WesternRealm.OnConquered)
    public static bool Sharing { get; private set; }
    private static PowerBalanceRules Rules => PowerBalanceRules.Config;
    private static double Now => World.world.getCurWorldTime();

    public static void Load(PowerBalanceData saved)
    {
        Book = saved ?? new PowerBalanceData();
        Book.seats ??= new List<long>();
        Book.signed ??= new List<long>();
        Book.winners ??= new List<long>();
        Book.losers ??= new List<long>();
        Book.partitioned ??= new Dictionary<long, double>();
    }

    public static PowerBalanceData Save() => Book;
    public static void ResetWorldState() => Load(null);

    #region 别处来问

    public static bool Seated(Kingdom kingdom) => Rules.enabled && kingdom?.data != null && Book.seats.Contains(WesternRealm.TopOf(kingdom).id);
    public static bool Dominant(Kingdom kingdom) => Rules.enabled && kingdom?.data != null && Book.dominant == kingdom.id;

    // 眼下独大，或几年前还独大(仗打输了国力先掉下来)
    private static bool Overbearing(Kingdom kingdom) => Rules.Overbearing(Dominant(kingdom),
        Book.last_dominant == kingdom.id && Book.last_dominant_at >= 0d && Book.last_dominant_at <= Now ? Date.getYearsSince(Book.last_dominant_at) : -1);

    // 和会约定的太平年月
    public static bool Truce(Kingdom attacker, Kingdom target)
    {
        if (!Rules.enabled || Book.truce_until <= Now || attacker == null || target == null) return false;
        long a = WesternRealm.TopOf(attacker).id, b = WesternRealm.TopOf(target).id;
        return a != b && Book.signed.Contains(a) && Book.signed.Contains(b);
    }

    // 国家窗口里的一句话；不是列强为空
    public static string Text(Kingdom kingdom)
    {
        if (!Seated(kingdom)) return null;
        string text = string.Format(LM.Get(Dominant(kingdom) ? "powers_dominant" : "powers_seat"), Book.seats.IndexOf(WesternRealm.TopOf(kingdom).id) + 1, Book.seats.Count);
        return Book.truce_until > Now && Book.signed.Contains(kingdom.id)
            ? text + "\n" + string.Format(LM.Get("powers_truce"), (int)Math.Ceiling((Book.truce_until - Now) / WorldPace.YearSeconds)) : text;
    }

    #endregion

    #region 席位

    private static bool Counts(Kingdom kingdom) => Merchants.Alive(kingdom) && WesternRealm.TopOf(kingdom) == kingdom && WesternRealm.Applies(kingdom) &&
        !StateModernization.IsModernPower(kingdom) && TechnologySystem.GetEraTier(CultureService.GetRealmCulture(kingdom)) >= Rules.from_era;

    private static double Power(Kingdom kingdom) => FeudalVassalService.GetWarPower(kingdom, true);

    private static List<Kingdom> Seats() => Book.seats.Select(Merchants.Realm).Where(kingdom => kingdom != null).ToList();

    // 每年，排在反霸同盟结散之前
    public static void Yearly()
    {
        if (!Rules.enabled) return;
        List<(Kingdom kingdom, double power)> ranked = World.world.kingdoms.list.Where(Counts).Select(kingdom => (kingdom, power: Power(kingdom)))
            .OrderByDescending(entry => entry.power).ThenBy(entry => entry.kingdom.id).ToList();
        double[] powers = ranked.Select(entry => entry.power).ToArray();
        int seats = Rules.Seats(powers);
        if (seats > 0 && Book.seats.Count == 0)
            Tell(ranked[0].kingdom, "powers_formed_log", string.Join(LM.Get("list_separator"), ranked.Take(seats).Select(entry => entry.kingdom.GetKingdomName())));
        Book.seats = ranked.Take(seats).Select(entry => entry.kingdom.id).ToList();
        long before = Book.dominant;
        Book.dominant = seats > 0 && Rules.Dominant(powers, seats, ranked[0].kingdom.id == before) ? ranked[0].kingdom.id : -1L;
        if (Book.dominant >= 0)
        {
            Book.last_dominant = Book.dominant;
            Book.last_dominant_at = Now;
        }
        if (Book.dominant >= 0 && Book.dominant != before) Tell(ranked[0].kingdom, "powers_dominant_log", ranked[0].kingdom.GetKingdomName());
        foreach (long id in Book.partitioned.Keys.Where(id => Merchants.Realm(id) == null).ToList()) Book.partitioned.Remove(id);
        if (seats > 0) Partition();
    }

    #endregion

    #region 和会

    // 仗打完：几家列强卷进来的大战，记下胜败，下个月开和会(这时和约的条款还没走完)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (!Rules.enabled || war?.data == null || Book.seats.Count == 0 || winner is not (WarWinner.Attackers or WarWinner.Defenders)) return;
        List<long> Side(IEnumerable<Kingdom> side) => side.Where(kingdom => kingdom?.data != null).Select(kingdom => WesternRealm.TopOf(kingdom).id).Distinct().Where(Book.seats.Contains).ToList();
        List<long> attackers = Side(war.getAttackers()), defenders = Side(war.getDefenders());
        (List<long> won, List<long> lost) = winner == WarWinner.Attackers ? (attackers, defenders) : (defenders, attackers);
        if (!Rules.GreatWar(won.Count, lost.Count, war.getAge()) || won.Intersect(lost).Any()) return;
        Book.winners = won;
        Book.losers = lost;
    }

    public static void Monthly()
    {
        if (!Rules.enabled || Book.losers.Count == 0) return;
        List<Kingdom> won = Book.winners.Select(Merchants.Realm).Where(kingdom => kingdom != null).ToList();
        List<Kingdom> lost = Book.losers.Select(Merchants.Realm).Where(kingdom => kingdom != null).ToList();
        Book.winners.Clear();
        Book.losers.Clear();
        if (won.Count == 0 || lost.Count == 0 || SecessionGate.Forbids()) return;
        Kingdom host = won.OrderByDescending(Power).First();
        int returned = 0;
        Kingdom buffer = null, humbled = null;
        Sharing = true;
        try
        {
            foreach (Kingdom loser in lost)
            {
                foreach (City city in loser.cities.ToList())
                {
                    if (city == loser.capital || WesternTitles.ClaimYearsLeft(city) < 0f || WesternTitles.LordOf(city) is not { } lord) continue;
                    if (!Merchants.Alive(lord) || lord == loser || WesternRealm.TopOf(lord) == loser) continue;
                    city.joinAnotherKingdom(lord);
                    if (city.kingdom == lord) returned++;
                }
                if (buffer != null || !Overbearing(loser)) continue;
                buffer = Buffer(loser, won);
                humbled = loser;
            }
        }
        finally
        {
            Sharing = false;
        }
        foreach (Kingdom loser in lost) loser.GetOrCreate().west_infamy = 0f;
        Book.signed = Book.seats.Union(won.Concat(lost).Select(kingdom => kingdom.id)).ToList();
        Book.truce_until = Now + Rules.congress_truce * (double)WorldPace.YearSeconds;
        Tell(host, "powers_congress_log", host.capital?.GetCityName() ?? host.GetKingdomName(), returned, Rules.congress_truce);
        if (buffer != null) Tell(buffer, "powers_buffer_log", humbled.GetKingdomName(), buffer.GetKingdomName());
    }

    // 从独大之国挨着战胜国的一侧割出几座连着的城，另立一国
    private static Kingdom Buffer(Kingdom loser, List<Kingdom> won)
    {
        bool Facing(City city) => Touching(city).Any(other => won.Contains(WesternRealm.TopOf(other)));
        City seed = loser.cities.Where(city => city != loser.capital && Facing(city)).OrderByDescending(city => Merchants.Distance(city, loser.capital)).FirstOrDefault();
        if (seed == null || loser.countCities() <= Rules.buffer_cities * 2) return null;
        var cluster = new List<City> { seed };
        for (int i = 0; i < cluster.Count && cluster.Count < Rules.buffer_cities; i++)
            foreach (City next in (IEnumerable<City>)cluster[i].neighbours_cities ?? Array.Empty<City>())
                if (cluster.Count < Rules.buffer_cities && next != null && next.kingdom == loser && next != loser.capital && !cluster.Contains(next)) cluster.Add(next);
        return SecessionGate.Sanctioned(() => AdministrativeControlSystem.ReleaseToLocal(loser, cluster, _ => "restore", out _));
    }

    private static IEnumerable<Kingdom> Touching(City city) => ((IEnumerable<City>)city.neighbours_cities ?? Array.Empty<City>())
        .Where(Merchants.Alive).Select(next => next.kingdom).Where(kingdom => kingdom != city.kingdom && Merchants.Alive(kingdom)).Distinct();

    #endregion

    #region 瓜分

    // 一年至多分一国
    private static void Partition()
    {
        if (SecessionGate.Forbids() || DiplomacyLaws.WarBlocked) return;
        List<Kingdom> seats = Seats();
        foreach (Kingdom victim in World.world.kingdoms.list.ToList())
        {
            if (!Merchants.Alive(victim) || seats.Contains(victim) || WesternRealm.TopOf(victim) != victim || !WesternRealm.Applies(victim) || victim.cities.Count == 0) continue;
            if (victim.hasReligion() && PapacySystem.Papacy(victim.religion) == victim || WesternRealm.Conqueror(victim)) continue;
            if (Book.partitioned.TryGetValue(victim.id, out double last) && Date.getYearsSince(last) < Rules.partition_gap) continue;
            var around = new HashSet<Kingdom>(victim.cities.Where(Merchants.Alive).SelectMany(Touching).Select(WesternRealm.TopOf));
            // 有姻亲、同盟之约的不来分
            List<Kingdom> takers = seats.Where(seat => around.Contains(seat) && !WarGate.Forbidden(seat, victim) && !seat.isInWarWith(victim)).ToList();
            // 正互相打仗的坐不到一起：强的先占位
            var party = new List<Kingdom>();
            foreach (Kingdom taker in takers)
                if (!party.Any(other => other.isInWarWith(taker))) party.Add(taker);
            takers = party;
            if (takers.Count < 2) continue;
            if (!Rules.Prey(Power(victim), takers.Min(Power), UnityEngine.Random.value)) continue;
            // 每家都得有自己够得着的城，城少的先挑；凑不出两家就不成瓜分
            bool all = Rules.Slice(victim.cities.Count) >= victim.cities.Count;
            var reach = takers.ToDictionary(taker => taker, taker => Within(victim, taker, all).ToList());
            takers = takers.Where(taker => reach[taker].Count > 0).OrderBy(taker => reach[taker].Count).ToList();
            if (takers.Count < 2 || takers.SelectMany(taker => reach[taker]).Distinct().Count() < takers.Count) continue;
            Share(victim, takers);
            return;
        }
    }

    // 弱国里挨着这一家的城；没到分完的时候不算都城
    private static IEnumerable<City> Within(Kingdom victim, Kingdom taker, bool all) => victim.cities.Where(city => Merchants.Alive(city) && (all || city != victim.capital) &&
        Touching(city).Any(other => WesternRealm.TopOf(other) == taker));

    private static void Share(Kingdom victim, List<Kingdom> takers)
    {
        string name = victim.GetKingdomName();
        int total = victim.cities.Count, slice = Math.Min(total, Math.Max(Rules.Slice(total), takers.Count)), taken = 0;
        var got = takers.ToDictionary(taker => taker, _ => 0);
        Sharing = true;
        try
        {
            // 轮流各取一座挨着自己的，离自己都城近的在先；不分完时不动都城
            for (bool any = true; any && taken < slice;)
            {
                any = false;
                foreach (Kingdom taker in takers)
                {
                    if (taken >= slice || !Merchants.Alive(victim)) break;
                    City city = Within(victim, taker, slice >= total)
                        .OrderBy(item => item == victim.capital ? 1 : 0).ThenBy(item => taker.capital == null ? 0f : Merchants.Distance(item, taker.capital)).FirstOrDefault();
                    if (city == null) continue;
                    city.joinAnotherKingdom(taker);
                    if (city.kingdom != taker) continue;
                    got[taker]++;
                    taken++;
                    any = true;
                }
            }
        }
        finally
        {
            Sharing = false;
        }
        if (taken == 0) return;
        Book.partitioned[victim.id] = Now;
        Kingdom first = got.OrderByDescending(pair => pair.Value).First().Key;
        Tell(first, taken >= total ? "powers_partition_end_log" : "powers_partition_log", string.Join(LM.Get("list_separator"), got.Where(pair => pair.Value > 0).Select(pair => pair.Key.GetKingdomName())), name, taken);
    }

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"[EmpireCraft][均势] {text}");
    }
}
