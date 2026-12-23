using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战后结算(用户 2026-12-08"战后根据胜利点数走结算, 通常在3个月内完成, 类似钢铁雄心3的机制""做一个结算窗口, 然后放在帝国的战争"；
// 问答定：战功记分、按城买、与议和台合成一套点数；示意图 Tasks/ui-mockups/war-settlement.png)：
// 国战分出胜负(一方失点过半、主城池失守、认输)后不再当场按开战目标一次结清，而是停火进结算，至多三个月——
//   · 第 1 月 报所求：战胜各国按战功(WarMerit)从高到低挑。主战胜国先拿开战目标的主项(主城池，或称臣、扶立这类条款；
//     战功不够也给，花光为止——攻下主城池即拿到的规矩不变)，再是开战目标里别的城、自家法理的城、自己占着过半的城；
//     随战的各国只挑自家法理的城和自己占着的城。够不着的(隔第三国、水师辐射外)不可求；
//   · 第 2 月 裁定：同一座城几家都要的，战功高者得，另一家退点；不是失点过半请降的(也不是吞并之战)，不割都城、不割过半城池；
//   · 第 3 月 和约生效：城易主、称臣等逐项落实；余点按十年户均年入折成赔款；没人要的占领地战争结束时已经归还。
// 价目见 WarPointRules(城价、远近、归属、矿藏)与 PeaceTermRules(称臣等条款按全境的几成)。
// 结算挂在战败国名下(KingdomExtraData.settlements)，随存档走；战败国没了就作罢。
// 不走结算的照旧：没分胜负的议和(议和台，折价已是同一张点数表)；统一战争、法统内战、开国雄主之战、剧本点名的仗、全面战争；
// 劫掠、羁縻、继承这类有自己收场的目标；叛乱、独立、索取法理等有自己结局的战争。
public static class WarSettlement
{
    // 几个月后裁定、几个月后生效(从停火算)
    public const int RulingMonth = 1, EffectMonth = 2;

    private static readonly List<WarSettlementData> Active = new();
    private static bool _indexed;
    private static int _frame;

    public static void ResetWorldState()
    {
        Active.Clear();
        _indexed = false;
    }

    #region 算术(不碰游戏对象)

    public static int Spent(List<SettlementClaim> claims, long buyer)
    {
        int sum = 0;
        foreach (SettlementClaim claim in claims)
            if (claim.buyer_id == buyer) sum += claim.price;
        return sum;
    }

    // 关于一座城的所求(割让、立傀儡、租借)：同一座城只能归一家
    public static bool IsCity(SettlementClaim claim) =>
        (PeaceTermKind)claim.kind is PeaceTermKind.City or PeaceTermKind.Puppet or PeaceTermKind.Lease;

    // 同一座城几家都要：战功高者得(一样高的按先报的)，别家的撤掉。返回撤掉的
    public static List<SettlementClaim> Resolve(List<SettlementClaim> claims, Func<long, int> merit)
    {
        var removed = new List<SettlementClaim>();
        var winner = new Dictionary<long, SettlementClaim>();
        foreach (SettlementClaim claim in claims)
        {
            if (!IsCity(claim)) continue;
            if (!winner.TryGetValue(claim.city_id, out SettlementClaim held)) winner[claim.city_id] = claim;
            else if (merit(claim.buyer_id) > merit(held.buyer_id))
            {
                removed.Add(held);
                winner[claim.city_id] = claim;
            }
            else removed.Add(claim);
        }
        foreach (SettlementClaim claim in removed) claims.Remove(claim);
        return removed;
    }

    // 不许深割时：都城不割(它就是主城池的除外)，割走的城不过半。从后报的撤起，开战目标的主项不撤。返回撤掉的
    public static List<SettlementClaim> Trim(List<SettlementClaim> claims, long capital, long mainCity, int cities)
    {
        var removed = new List<SettlementClaim>();
        foreach (SettlementClaim claim in claims.ToList())
            if ((PeaceTermKind)claim.kind != PeaceTermKind.Lease && IsCity(claim) && claim.city_id == capital && capital != mainCity)
            {
                claims.Remove(claim);
                removed.Add(claim);
            }
        int limit = Math.Max(1, cities / 2), taken = claims.Count(claim => IsCity(claim) && (PeaceTermKind)claim.kind != PeaceTermKind.Lease);
        for (int i = claims.Count - 1; i >= 0 && taken > limit; i--)
        {
            SettlementClaim claim = claims[i];
            if (!IsCity(claim) || (PeaceTermKind)claim.kind == PeaceTermKind.Lease || claim.goal) continue;
            claims.RemoveAt(i);
            removed.Add(claim);
            taken--;
        }
        return removed;
    }

    // 按顺序挑：买得起就要，买不起的跳过；guaranteed 的(开战目标主项)不够也给，花光为止。返回 (候选下标, 实付)
    public static List<(int index, int paid)> Pick(int budget, IReadOnlyList<(int price, bool guaranteed)> candidates)
    {
        var picked = new List<(int, int)>();
        int left = Math.Max(0, budget);
        for (int i = 0; i < candidates.Count; i++)
        {
            (int price, bool guaranteed) = candidates[i];
            if (price <= 0 && !guaranteed) continue;
            if (price <= left)
            {
                picked.Add((i, Math.Max(0, price)));
                left -= Math.Max(0, price);
            }
            else if (guaranteed)
            {
                picked.Add((i, left));
                left = 0;
            }
        }
        return picked;
    }

    #endregion

    #region 进结算

    // 这场仗分出胜负后走不走结算
    public static bool Applies(War war)
    {
        if (war?.data == null || !WarGoalSystem.UsesPeaceTable(war)) return false;
        WarExtension.WarExtraData data = war.GetOrCreate();
        if (data.scripted_war || war.isTotalWar() || data.war_goal is WarGoal.羁縻 or WarGoal.继承 or WarGoal.劫掠) return false;
        return !WarlordEraSystem.IsCivilWar(war) && !RulerTraitSystem.IsFounderUnificationWar(war) &&
               !UnificationSystem.IsUnificationWar(war) && !SubTianxia.Punitive(war);
    }

    // 战争收尾(WarGoalSystem.Settle，清掉占领之前)：记下战功与各家占着的地，战胜各国报所求。返回 false = 没进结算，照旧按目标结
    public static bool Begin(War war, bool attackersWon)
    {
        try
        {
            if (!Applies(war)) return false;
            Kingdom lead = attackersWon ? war.main_attacker : war.main_defender, loser = attackersWon ? war.main_defender : war.main_attacker;
            if (lead?.data == null || loser?.data == null || lead.isRekt() || loser.isRekt() || lead == loser) return false;
            WarExtension.WarExtraData extra = war.GetOrCreate();
            WarMerit.Sheet sheet = WarMerit.Of(war);
            var data = new WarSettlementData
            {
                war_id = war.data.id, war_name = war.data.name ?? "", started_at = World.world.getCurWorldTime(), loser_id = loser.id,
                lead_id = lead.id, attackers_won = attackersWon, goal = (int)WarGoalSystem.Get(war),
                main_city_id = attackersWon ? extra.goal_main_city_id : -1L, loser_realm = PeaceTermRules.RealmValue(loser),
                lost_share = (float)(attackersWon ? sheet.defenderShare : sheet.attackerShare)
            };
            data.deep = data.lost_share >= WarPointRules.DefeatShare || attackersWon && WarGoalSystem.Get(war) == WarGoal.吞并;
            foreach (Kingdom kingdom in attackersWon ? war._list_attackers : war._list_defenders)
            {
                if (kingdom?.data == null || kingdom.isRekt()) continue;
                WarMerit.Entry entry = sheet.Of(kingdom);
                data.victors.Add(new SettlementVictor
                {
                    kingdom_id = kingdom.id, merit = entry.Total, occupation = entry.occupation, cities = entry.cities, kills = entry.kills,
                    battles = entry.battles
                });
                foreach (City city in loser.cities)
                {
                    int total = city?.zones?.Count ?? 0;
                    if (total == 0 || city.isRekt()) continue;
                    int held = city.GetOccupiedTileZoneCount(kingdom);
                    if (held > 0) data.holds.Add(new SettlementHold { city_id = city.id, kingdom_id = kingdom.id, share = Math.Min(1f, held / (float)total) });
                }
            }
            if (data.victors.All(victor => victor.kingdom_id != lead.id)) return false;
            // 战功高的在前，主战胜国同分时在前
            data.victors.Sort((a, b) => a.merit != b.merit ? b.merit.CompareTo(a.merit) : (b.kingdom_id == lead.id).CompareTo(a.kingdom_id == lead.id));
            List<PeaceTerm> goalTerms = attackersWon ? PeaceTable.Offer(war).terms.Where(term => !term.by_attacker).ToList() : new List<PeaceTerm>();
            data.goal_cities = goalTerms.Where(term => term.city_id >= 0).Select(term => term.city_id).Distinct().ToList();
            foreach (SettlementVictor victor in data.victors) AutoClaim(data, victor, victor.kingdom_id == lead.id ? goalTerms : null);
            // 开战目标里落在守方别国手里的城不归这场结算管(结算只跟主守国算账)：照旧当场割
            List<City> allied = attackersWon ? WarObjective.CedeAlliedTargets(war, lead, loser) : new List<City>();
            var list = loser.GetOrCreate().settlements ??= new List<WarSettlementData>();
            list.Add(data);
            EnsureIndex();
            if (!Active.Contains(data)) Active.Add(data);
            string line = string.Format(LM.Get("settle_log_begin"), loser.GetKingdomName(), lead.GetKingdomName(),
                data.victors.Sum(victor => victor.merit));
            WarChronicle.Record(war, WarChronicle.End, line);
            LogService.LogInfo($"[EmpireCraft][结算] {war.data.name}：{line}；所求 {Describe(data)}" +
                               $"｜{(attackersWon ? "攻方胜" : "守方胜")}、目标 {(WarGoal)data.goal}、" +
                               $"目标条款 {string.Join("/", goalTerms.Select(term => term.kind.ToString()))}、" +
                               $"守方别国的目标城当场割 {allied.Count} 座、" +
                               $"败方失点 {data.lost_share:P0}、全境 {data.loser_realm}、战胜 {data.victors.Count} 国、占着 {data.holds.Count} 处");
            return true;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][结算] 进结算失败: {exception.Message}");
            return false;
        }
    }

    #endregion

    #region 查询

    private static void EnsureIndex()
    {
        if (_indexed || World.world?.kingdoms == null) return;
        _indexed = true;
        Active.Clear();
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            List<WarSettlementData> list = kingdom.GetOrCreate().settlements;
            if (list != null) Active.AddRange(list);
        }
    }

    public static IReadOnlyList<WarSettlementData> All()
    {
        EnsureIndex();
        return Active;
    }

    public static WarSettlementData Find(War war)
    {
        if (war?.data == null) return null;
        EnsureIndex();
        return Active.Find(data => data.war_id == war.data.id);
    }

    // 这些国家(一个帝国连同成员)牵涉到的结算：是战胜国之一，或是战败国
    public static List<WarSettlementData> Involving(ICollection<Kingdom> realms)
    {
        EnsureIndex();
        var result = new List<WarSettlementData>();
        if (realms == null || Active.Count == 0) return result;
        var ids = new HashSet<long>(realms.Where(kingdom => kingdom != null).Select(kingdom => kingdom.id));
        foreach (WarSettlementData data in Active)
            if (ids.Contains(data.loser_id) || data.victors.Any(victor => ids.Contains(victor.kingdom_id))) result.Add(data);
        return result;
    }

    public static Kingdom Loser(WarSettlementData data) => World.world.kingdoms.get(data.loser_id);
    public static Kingdom Lead(WarSettlementData data) => World.world.kingdoms.get(data.lead_id);

    public static int Months(WarSettlementData data) =>
        World.world.getCurWorldTime() < data.started_at ? 0 : Date.getMonthsSince(data.started_at);

    public static SettlementVictor Victor(WarSettlementData data, long kingdom) => data.victors.Find(victor => victor.kingdom_id == kingdom);

    public static int Left(WarSettlementData data, long kingdom) => (Victor(data, kingdom)?.merit ?? 0) - Spent(data.claims, kingdom);

    private static float HeldBy(WarSettlementData data, long city, long kingdom)
    {
        foreach (SettlementHold hold in data.holds)
            if (hold.city_id == city && hold.kingdom_id == kingdom) return hold.share;
        return 0f;
    }

    private static float HeldByOthers(WarSettlementData data, long city, long kingdom)
    {
        float best = 0f;
        foreach (SettlementHold hold in data.holds)
            if (hold.city_id == city && hold.kingdom_id != kingdom) best = Math.Max(best, hold.share);
        return best;
    }

    // buyer 买这座城的报价(远近、归属、矿藏都按买方算)
    public static WarPointRules.Quote Quote(WarSettlementData data, Kingdom buyer, City city)
    {
        WarPointRules.Quote quote = WarPointRules.QuoteFor(city, buyer, HeldBy(data, city.id, buyer.id), HeldByOthers(data, city.id, buyer.id));
        // 仗打到了那里就求得着：主战胜国开战目标里的城、自己占着过半的城，陆上水上都接不上时按最远一档
        // (圣战、跨海远征的目标城本来就不接壤；不放开的话赢了也拿不到)
        if (!quote.Reachable && WarPointRules.Of(city) != null &&
            (quote.ownHeld >= WarPointRules.HeldShare ||
             buyer.id == data.lead_id && (city.id == data.main_city_id || data.goal_cities != null && data.goal_cities.Contains(city.id))))
        {
            quote.distance = WarPointRules.HopFactors[WarPointRules.HopFactors.Length - 1];
            quote.price = WarPointRules.CityPrice(quote.land, quote.minerals, quote.distance, quote.ownership);
        }
        return quote;
    }

    // 民族意识(近代割他国本土另加，立傀儡加得少，见 OccupationPuppetSystem)
    public static int Nation(Kingdom loser, Kingdom buyer, City city, PeaceTermKind kind) =>
        kind is PeaceTermKind.City or PeaceTermKind.Puppet or PeaceTermKind.Lease
            ? OccupationPuppetSystem.Resistance(city, loser, buyer, kind != PeaceTermKind.City) : 0;

    // 一项所求值多少点；0 = 不可求
    public static int Price(WarSettlementData data, Kingdom buyer, SettlementClaim claim)
    {
        Kingdom loser = Loser(data);
        if (loser?.data == null || buyer?.data == null) return 0;
        var kind = (PeaceTermKind)claim.kind;
        switch (kind)
        {
            case PeaceTermKind.City:
            case PeaceTermKind.Puppet:
            case PeaceTermKind.Lease:
            {
                City city = World.world.cities.get(claim.city_id);
                if (city?.data == null || city.isRekt() || city.kingdom != loser) return 0;
                WarPointRules.Quote quote = Quote(data, buyer, city);
                if (!quote.Reachable) return 0;
                int price = quote.price + Nation(loser, buyer, city, kind);
                return kind == PeaceTermKind.Lease ? Math.Max(1, (int)Math.Round(price * PeaceTermRules.LeaseShare)) : price;
            }
            case PeaceTermKind.Tribute:
                return PeaceTermRules.TributeValue(loser, buyer, claim.resource);
            case PeaceTermKind.Indemnity:
                return PeaceTermRules.MoneyValue(loser, PeaceTermRules.IndemnityAmount(loser, claim.tier));
            case PeaceTermKind.Vassal:
                return PeaceTermRules.Share(loser, SubjectRules.VassalShare(loser, buyer));
            case PeaceTermKind.Protectorate:
                return PeaceTermRules.Share(loser, PeaceTermRules.ProtectorateShare);
            case PeaceTermKind.Install:
                return PeaceTermRules.Share(loser, PeaceTermRules.InstallShare);
            case PeaceTermKind.Convert:
                return PeaceTermRules.Share(loser, PeaceTermRules.ConvertShare);
            case PeaceTermKind.Trade:
                return Math.Max(5, PeaceTermRules.Share(loser, PeaceTermRules.TradeShare));
        }
        return 0;
    }

    private static PeaceTerm Term(SettlementClaim claim) => new()
    {
        kind = (PeaceTermKind)claim.kind, by_attacker = false, city_id = claim.city_id, tier = claim.tier, resource = claim.resource
    };

    private static string Slot(SettlementClaim claim) =>
        IsCity(claim) ? "city:" + claim.city_id : claim.kind + ":" + claim.buyer_id + ":" + (claim.resource ?? "");

    // 这一家已经报了这一项(同一座城、同一种条款)
    public static SettlementClaim Claimed(WarSettlementData data, long buyer, SettlementClaim claim)
    {
        string slot = Slot(claim);
        return data.claims.Find(other => other.buyer_id == buyer && Slot(other) == slot);
    }

    // 这座城别家也求了：返回战功最高的那一家(没有返回 null)
    public static SettlementVictor Contender(WarSettlementData data, long city, long buyer)
    {
        SettlementVictor best = null;
        foreach (SettlementClaim claim in data.claims)
        {
            if (claim.buyer_id == buyer || !IsCity(claim) || claim.city_id != city) continue;
            SettlementVictor victor = Victor(data, claim.buyer_id);
            if (victor != null && (best == null || victor.merit > best.merit)) best = victor;
        }
        return best;
    }

    // 余点折成赔款大约多少钱(生效时才真算，这里给界面估个数)
    public static long LeftoverMoney(WarSettlementData data)
    {
        Kingdom loser = Loser(data);
        if (loser?.data == null || loser.isRekt() || !TreasurySystem.Enabled(loser)) return 0L;
        long treasury = Math.Max(0L, loser.GetTreasuryBalance()), total = 0L;
        foreach (SettlementVictor victor in data.victors)
        {
            int left = victor.merit - Spent(data.claims, victor.kingdom_id);
            if (left > 0) total += (long)(treasury * PeaceTermRules.TreasuryShareFor(loser, left));
        }
        return Math.Min(treasury, total);
    }

    // 这一项求不了的原因键；求得了返回 null
    public static string Unavailable(WarSettlementData data, Kingdom buyer, SettlementClaim claim)
    {
        Kingdom loser = Loser(data);
        if (loser?.data == null || buyer?.data == null || loser.isRekt() || buyer.isRekt()) return "peace_reason_gone";
        var kind = (PeaceTermKind)claim.kind;
        // 称臣、扶立、改宗、通商、赔款、保护国只归主战胜国
        if (buyer.id != data.lead_id && kind is not (PeaceTermKind.City or PeaceTermKind.Puppet or PeaceTermKind.Lease or PeaceTermKind.Tribute))
            return "settle_reason_lead_only";
        string reason = PeaceTable.UnavailableBetween(loser, buyer, Term(claim));
        if (reason != null) return reason;
        if (IsCity(claim))
        {
            City city = World.world.cities.get(claim.city_id);
            if (city?.data == null || !Quote(data, buyer, city).Reachable) return "settle_reason_unreachable";
        }
        return null;
    }

    // buyer 能求的东西，连同求不了的(reason 为原因键)；城按买方的价从低到高
    public static List<(SettlementClaim claim, string reason)> Options(WarSettlementData data, Kingdom buyer)
    {
        var list = new List<(SettlementClaim, string)>();
        Kingdom loser = Loser(data);
        if (loser?.cities == null || buyer?.data == null) return list;
        bool dependent = WarlordEraSystem.Dependent(buyer), colonial = !dependent && ColonySystem.ColonialPower(buyer);

        void Add(PeaceTermKind kind, long city = -1L, int tier = PeaceTermRules.StandardIndemnity, string resource = null)
        {
            var claim = new SettlementClaim { buyer_id = buyer.id, kind = (int)kind, city_id = city, tier = tier, resource = resource };
            string reason = Unavailable(data, buyer, claim);
            claim.price = reason == null ? Price(data, buyer, claim) : 0;
            list.Add((claim, reason));
        }

        foreach (City city in loser.cities.Where(city => city?.data != null && !city.isRekt())
                     .OrderByDescending(city => HeldBy(data, city.id, buyer.id)).ThenByDescending(WarPointRules.Base).ToList())
        {
            bool national = OccupationPuppetSystem.NationalLand(city, loser, buyer);
            Add(PeaceTermKind.City, city.id);
            if (!dependent && national) Add(PeaceTermKind.Puppet, city.id);
            if (colonial && city != loser.capital && ColonySystem.Port(city) && ColonySystem.DistantOverseas(buyer, city))
                Add(PeaceTermKind.Lease, city.id);
        }
        foreach (string mineral in PeaceTermRules.TributeMinerals(loser, buyer)) Add(PeaceTermKind.Tribute, resource: mineral);
        if (buyer.id != data.lead_id) return list;
        for (int tier = 0; tier < PeaceTermRules.IndemnityTiers.Length; tier++) Add(PeaceTermKind.Indemnity, tier: tier);
        Add(PeaceTermKind.Vassal);
        Add(PeaceTermKind.Protectorate);
        Add(PeaceTermKind.Install);
        Add(PeaceTermKind.Trade);
        Add(PeaceTermKind.Convert);
        return list;
    }

    #endregion

    #region 报所求

    // 一家照规矩自己挑(见类头)；goalTerms = 主战胜国开战目标折成的条款(守方出的那些)
    private static void AutoClaim(WarSettlementData data, SettlementVictor victor, List<PeaceTerm> goalTerms)
    {
        Kingdom buyer = World.world.kingdoms.get(victor.kingdom_id), loser = Loser(data);
        if (buyer?.data == null || loser?.cities == null) return;
        var wanted = new List<SettlementClaim>();
        var slots = new HashSet<string>();

        void Want(PeaceTermKind kind, long city = -1L, int tier = PeaceTermRules.StandardIndemnity, string resource = null, bool goal = false)
        {
            var claim = new SettlementClaim { buyer_id = buyer.id, kind = (int)kind, city_id = city, tier = tier, resource = resource, goal = goal };
            if (!slots.Add(Slot(claim)) || data.claims.Any(other => other.buyer_id == buyer.id && Slot(other) == Slot(claim))) return;
            if (Unavailable(data, buyer, claim) != null) return;
            claim.price = Price(data, buyer, claim);
            if (claim.price > 0) wanted.Add(claim);
        }

        PeaceTermKind Cession(City city) =>
            OccupationPuppetSystem.NationalLand(city, loser, buyer) && !WarlordEraSystem.Dependent(buyer) ? PeaceTermKind.Puppet : PeaceTermKind.City;

        if (goalTerms != null)
        {
            // 开战目标：主城池(或唯一的那项条款)是主项，战功不够也给；搭着别的条款的赔款不用报，余点自会折成赔款
            // (只为赔款打的仗，赔款就是主项：不然战功少的时候赢了反倒拿不到以前那笔标准赔款)
            bool single = goalTerms.Count == 1;
            foreach (PeaceTerm term in goalTerms.OrderByDescending(term => term.city_id >= 0 && term.city_id == data.main_city_id))
            {
                if (term.kind == PeaceTermKind.Indemnity && !single) continue;
                Want(term.kind, term.city_id, term.tier, term.resource, goal: term.city_id >= 0 ? term.city_id == data.main_city_id : single);
            }
        }
        List<City> cities = loser.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        // 自家法理的城，再是自己占着过半的城(占得多的在前)
        // 西方之国的君主一代只取一块王国法理，那一块以外的城不要(见 WesternRealm.MayTake)
        foreach (City city in WesternRealm.Takeable(buyer, cities)) Want(Cession(city), city.id);
        // 西方之国只取宣称之地：自己占着、却没有宣称的城不要(见 WesternRealm)
        if (!WesternRealm.Applies(buyer) || WesternRealm.Conqueror(buyer))
            foreach (City city in cities.Where(city => HeldBy(data, city.id, buyer.id) >= WarPointRules.HeldShare &&
                                                       WesternRealm.MayTake(buyer, city))
                         .OrderByDescending(city => HeldBy(data, city.id, buyer.id)))
                Want(Cession(city), city.id);
        int budget = victor.merit - Spent(data.claims, buyer.id);
        foreach ((int index, int paid) in Pick(budget, wanted.Select(claim => (claim.price, claim.goal)).ToList()))
        {
            wanted[index].price = paid;
            data.claims.Add(wanted[index]);
        }
    }

    #endregion

    #region 裁定、生效

    // 每帧问一次(WarGoalSystem.Tick)，自己限频
    public static void Tick()
    {
        if (World.world == null || ++_frame % 45 != 0) return;
        EnsureIndex();
        if (Active.Count == 0) return;
        foreach (WarSettlementData data in Active.ToList())
        {
            try
            {
                Kingdom loser = Loser(data);
                if (loser?.data == null || loser.isRekt() || loser.cities == null || loser.cities.Count == 0)
                {
                    Close(data, loser);
                    continue;
                }
                int months = Months(data);
                if (data.stage == 0 && months >= RulingMonth) Rule(data);
                if (data.stage >= 1 && months >= EffectMonth) Apply(data);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][结算] {data.war_name} 结算失败: {exception.Message}");
                Close(data, Loser(data));
            }
        }
    }

    private static void Close(WarSettlementData data, Kingdom loser)
    {
        Active.Remove(data);
        loser?.GetOrCreate().settlements?.Remove(data);
    }

    private static War WarOf(WarSettlementData data) => World.world.wars.get(data.war_id);

    private static string Name(long kingdom) => World.world.kingdoms.get(kingdom)?.GetKingdomName() ?? "—";

    // 第 2 月裁定：撞车的战功高者得；不许深割的撤掉都城与过半的城；作不得数的(城已不在战败国手里)撤掉
    public static void Rule(WarSettlementData data)
    {
        Kingdom loser = Loser(data);
        if (loser == null) return;
        data.claims.RemoveAll(claim => World.world.kingdoms.get(claim.buyer_id) is not Kingdom buyer || buyer.isRekt() ||
                                       Unavailable(data, buyer, claim) != null);
        foreach (SettlementClaim lost in Resolve(data.claims, id => Victor(data, id)?.merit ?? 0))
        {
            SettlementClaim winner = data.claims.Find(claim => IsCity(claim) && claim.city_id == lost.city_id);
            data.rulings.Add(string.Format(LM.Get("settle_ruling_contest"), World.world.cities.get(lost.city_id)?.GetCityName() ?? "—",
                Name(winner?.buyer_id ?? -1L), Victor(data, winner?.buyer_id ?? -1L)?.merit ?? 0, Name(lost.buyer_id),
                Victor(data, lost.buyer_id)?.merit ?? 0, lost.price));
        }
        if (!data.deep)
        {
            List<SettlementClaim> trimmed = Trim(data.claims, loser.capital?.id ?? -1L, data.main_city_id, loser.cities.Count);
            if (trimmed.Count > 0)
                data.rulings.Add(string.Format(LM.Get("settle_ruling_trim"), loser.GetKingdomName(), string.Join(LM.Get("list_separator"),
                    trimmed.Select(claim => World.world.cities.get(claim.city_id)?.GetCityName() ?? "—"))));
        }
        data.stage = 1;
        War war = WarOf(data);
        if (war?.data != null)
        {
            WarChronicle.Record(war, WarChronicle.End, string.Format(LM.Get("settle_log_ruled"), Describe(data)));
            foreach (string ruling in data.rulings) WarChronicle.Record(war, WarChronicle.End, ruling);
        }
    }

    // 第 3 月和约生效
    public static void Apply(WarSettlementData data)
    {
        Kingdom loser = Loser(data), lead = Lead(data);
        Close(data, loser);
        if (loser?.data == null || loser.isRekt()) return;
        // 裁定之后又添的所求可能再撞车：生效前再理一遍，一座城只归一家
        Resolve(data.claims, id => Victor(data, id)?.merit ?? 0);
        War war = WarOf(data);
        bool anything = false;
        var ceded = new Dictionary<long, List<City>>();
        // 主战胜国把战败国剩下的城全要了：整国并入
        HashSet<long> leadCities = new(data.claims.Where(claim => claim.buyer_id == data.lead_id && (PeaceTermKind)claim.kind == PeaceTermKind.City)
            .Select(claim => claim.city_id));
        HashSet<long> otherCities = new(data.claims.Where(claim => claim.buyer_id != data.lead_id && IsCity(claim) &&
                                                               (PeaceTermKind)claim.kind != PeaceTermKind.Lease).Select(claim => claim.city_id));
        bool annex = lead?.data != null && !lead.isRekt() && loser.cities.Count > 0 &&
                     loser.cities.All(city => city == null || leadCities.Contains(city.id) || otherCities.Contains(city.id)) && leadCities.Count > 0;
        foreach (SettlementClaim claim in data.claims.OrderBy(claim => claim.buyer_id == data.lead_id))
        {
            Kingdom buyer = World.world.kingdoms.get(claim.buyer_id);
            if (buyer?.data == null || buyer.isRekt()) continue;
            try
            {
                var kind = (PeaceTermKind)claim.kind;
                switch (kind)
                {
                    case PeaceTermKind.City:
                    case PeaceTermKind.Puppet:
                    {
                        City city = World.world.cities.get(claim.city_id);
                        if (city?.data == null || city.isRekt() || city.kingdom != loser) continue;
                        if (kind == PeaceTermKind.Puppet) OccupationPuppetSystem.QueueCession(city, buyer);
                        else if (!(annex && buyer == lead)) WarGoalSystem.QueueCession(city, buyer, data.unification);
                        if (!ceded.TryGetValue(buyer.id, out List<City> list)) ceded[buyer.id] = list = new List<City>();
                        list.Add(city);
                        break;
                    }
                    case PeaceTermKind.Lease:
                    {
                        City port = World.world.cities.get(claim.city_id);
                        if (port?.data == null || port.isRekt() || port.kingdom != loser) continue;
                        Kingdom lessee = buyer;
                        ColonySystem.Defer(() => ColonySystem.Lease(lessee, loser, new List<City> { port }));
                        break;
                    }
                    case PeaceTermKind.Protectorate:
                    {
                        Kingdom lord = buyer;
                        ColonySystem.Defer(() => ColonySystem.MakeProtectorate(lord, loser));
                        break;
                    }
                    case PeaceTermKind.Indemnity:
                        (double share, bool installments) = PeaceTermRules.IndemnityTiers[
                            Math.Max(0, Math.Min(PeaceTermRules.IndemnityTiers.Length - 1, claim.tier))];
                        WarReparationsSystem.Impose(loser, buyer, share, installments);
                        break;
                    case PeaceTermKind.Tribute:
                        ResourceTributeSystem.Impose(loser, buyer, claim.resource);
                        break;
                    case PeaceTermKind.Vassal:
                        WarGoalSystem.QueueVassal(buyer, loser);
                        break;
                    case PeaceTermKind.Install:
                        WarGoalSystem.TryInstall(buyer, loser);
                        break;
                    case PeaceTermKind.Trade:
                        if (TradeRouteSystem.ImposeTreaty(loser, buyer))
                            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_trade"), loser.GetKingdomName(),
                                buyer.GetKingdomName()), buyer);
                        break;
                    case PeaceTermKind.Convert:
                        WarGoalSystem.Convert(loser, buyer);
                        break;
                    default:
                        continue;
                }
                anything = true;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][结算] {(PeaceTermKind)claim.kind} 落实失败: {exception.Message}");
            }
        }
        if (annex) WarGoalSystem.QueueAnnex(loser, lead);
        foreach (KeyValuePair<long, List<City>> pair in ceded)
        {
            Kingdom buyer = World.world.kingdoms.get(pair.Key);
            if (buyer == null) continue;
            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_ceded_named"), loser.GetKingdomName(), buyer.GetKingdomName(),
                string.Join(LM.Get("list_separator"), pair.Value.Select(city => city.GetCityName()))), buyer);
        }
        // 余点折赔款(整国并入的不用赔了)
        if (!annex && TreasurySystem.Enabled(loser))
            foreach (SettlementVictor victor in data.victors)
            {
                Kingdom buyer = World.world.kingdoms.get(victor.kingdom_id);
                int left = victor.merit - Spent(data.claims, victor.kingdom_id);
                if (left <= 0 || buyer?.data == null || buyer.isRekt() || !TreasurySystem.Enabled(buyer)) continue;
                double share = PeaceTermRules.TreasuryShareFor(loser, left);
                if (share <= 0.005d) continue;
                WarReparationsSystem.Impose(loser, buyer, share, false);
                anything = true;
            }
        // 什么都没拿到(认输、罢兵，谈不上战功)：照旧按标准赔款
        if (!anything && lead?.data != null && !lead.isRekt()) WarReparationsSystem.Impose(loser, lead);
        string line = string.Format(LM.Get("settle_log_effect"), loser.GetKingdomName(), lead?.GetKingdomName() ?? "—", Describe(data));
        if (war?.data != null) WarChronicle.Record(war, WarChronicle.End, line);
        LogService.LogInfo($"[EmpireCraft][结算] {data.war_name}：{line}");
    }

    #endregion

    #region 神力(结算页上的按钮)

    public static bool Add(WarSettlementData data, Kingdom buyer, SettlementClaim claim)
    {
        if (data == null || buyer == null || Unavailable(data, buyer, claim) != null) return false;
        string slot = Slot(claim);
        if (data.claims.Any(other => other.buyer_id == buyer.id && Slot(other) == slot)) return false;
        claim.buyer_id = buyer.id;
        claim.price = Price(data, buyer, claim);
        claim.added = true;
        data.claims.Add(claim);
        return true;
    }

    public static void Remove(WarSettlementData data, SettlementClaim claim) => data?.claims.Remove(claim);

    public static void Clear(WarSettlementData data, long buyer) => data?.claims.RemoveAll(claim => claim.buyer_id == buyer);

    // 照战功自动分：清掉重来(开战目标的主项只有刚停火时知道，重分时按已有的留着)
    public static void AutoAssign(WarSettlementData data)
    {
        if (data == null) return;
        data.claims.RemoveAll(claim => !claim.goal);
        foreach (SettlementVictor victor in data.victors) AutoClaim(data, victor, null);
    }

    // 进下一月：没裁定的先裁定，裁定过的直接生效
    public static void Advance(WarSettlementData data)
    {
        if (data == null) return;
        if (data.stage == 0) Rule(data);
        else Apply(data);
    }

    public static void ApplyNow(WarSettlementData data)
    {
        if (data == null) return;
        if (data.stage == 0) Rule(data);
        Apply(data);
    }

    #endregion

    #region 文字

    // 一项所求的说法：(所求、小标、小标颜色)
    public static (string label, string tag, string tagHex) Label(WarSettlementData data, SettlementClaim claim)
    {
        Kingdom loser = Loser(data), buyer = World.world.kingdoms.get(claim.buyer_id);
        var kind = (PeaceTermKind)claim.kind;
        switch (kind)
        {
            case PeaceTermKind.City:
            case PeaceTermKind.Puppet:
            case PeaceTermKind.Lease:
            {
                City city = World.world.cities.get(claim.city_id);
                if (city?.data == null) return ("—", null, null);
                string label = kind == PeaceTermKind.City ? city.GetCityName()
                    : kind == PeaceTermKind.Puppet ? string.Format(LM.Get("peace_term_puppet"), city.GetCityName())
                    : string.Format(LM.Get("peace_term_lease"), city.GetCityName(), ColonySystem.LeaseYears);
                if (buyer?.data == null) return (label, null, null);
                var tags = new List<string>();
                string hex = "#8D9690";
                if (claim.goal || city.id == data.main_city_id)
                {
                    tags.Add(LM.Get("settle_tag_goal"));
                    hex = "#E8BC55";
                }
                if (loser?.capital == city)
                {
                    tags.Add(LM.Get("peace_tag_capital"));
                    hex = "#D0604C";
                }
                WarPointRules.Quote quote = Quote(data, buyer, city);
                if (quote.deJure) tags.Add(string.Format(LM.Get("settle_tag_dejure"), WarPointRules.DeJureFactor));
                else if (quote.ownHeld >= WarPointRules.HeldShare) tags.Add(string.Format(LM.Get("settle_tag_held"), WarPointRules.HeldFactor));
                else if (quote.allyHeld >= WarPointRules.HeldShare) tags.Add(string.Format(LM.Get("settle_tag_ally_held"), WarPointRules.AllyHeldFactor));
                if (quote.overseas) tags.Add(string.Format(LM.Get("settle_tag_overseas"), WarPointRules.OverseasFactor));
                else if (quote.hops > 0 && quote.hops <= WarPointRules.MaxHops)
                    tags.Add(string.Format(LM.Get("settle_tag_hops"), quote.hops, quote.distance));
                else if (quote.hops != 0 && quote.Reachable) tags.Add(string.Format(LM.Get("settle_tag_far"), quote.distance));
                if (tags.Count > 0 && hex == "#8D9690" && (quote.deJure || quote.ownHeld >= WarPointRules.HeldShare)) hex = "#7DB86A";
                return (label, tags.Count > 0 ? string.Join(" · ", tags) : null, hex);
            }
            case PeaceTermKind.Protectorate:
                return (string.Format(LM.Get("peace_term_protectorate"), buyer?.GetKingdomName() ?? ""), null, null);
            case PeaceTermKind.Indemnity:
                return (string.Format(LM.Get("peace_term_indemnity"), MoneyDisplay.Format(PeaceTermRules.IndemnityAmount(loser, claim.tier))),
                    LM.Get("peace_tier_" + claim.tier), "#8D9690");
            case PeaceTermKind.Tribute:
                return (string.Format(LM.Get("peace_term_tribute"), WarCatalog.ResourceName(claim.resource)),
                    string.Format(LM.Get("settle_tag_grade"), WarObjective.Value(claim.resource ?? "")), "#8FB8BC");
            case PeaceTermKind.Vassal:
                if (SubjectRules.SameTianxia(Loser(data), buyer))
                    return (string.Format(LM.Get("peace_term_incorporate"), buyer?.GetKingdomName() ?? ""), null, null);
                return (string.Format(LM.Get(buyer != null && FeudalVassalService.UsesFeudalVassals(buyer)
                    ? "peace_term_vassal_feudal" : "peace_term_vassal_tributary"), buyer?.GetKingdomName() ?? ""), null, null);
            case PeaceTermKind.Install:
            {
                Actor candidate = loser != null ? WarGoalSystem.InstallCandidate(loser) : null;
                return candidate != null ? (string.Format(LM.Get("peace_term_install"), candidate.getName()), null, null)
                    : (LM.Get("peace_term_install_any"), null, null);
            }
            case PeaceTermKind.Trade:
                return (LM.Get("peace_term_trade"), null, null);
            case PeaceTermKind.Convert:
                return (string.Format(LM.Get("peace_term_convert"), buyer?.religion?.name ?? ""), null, null);
        }
        return ("—", null, null);
    }

    // 各家所求写成一句：大梁得洛阳、偃师；河东军得河阳
    public static string Describe(WarSettlementData data)
    {
        var parts = new List<string>();
        foreach (SettlementVictor victor in data.victors)
        {
            List<string> items = data.claims.Where(claim => claim.buyer_id == victor.kingdom_id).Select(claim => Label(data, claim).label).ToList();
            if (items.Count > 0)
                parts.Add(string.Format(LM.Get("settle_clause"), Name(victor.kingdom_id), string.Join(LM.Get("list_separator"), items)));
        }
        return parts.Count == 0 ? LM.Get("settle_clause_none") : string.Join(LM.Get("settle_clause_separator"), parts);
    }

    #endregion
}
