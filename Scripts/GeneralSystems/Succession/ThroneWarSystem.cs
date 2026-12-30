using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王位之争(西方封建王国；用户 2026-12-23 "欧洲没有什么可玩性"，选"先做王位之争"。原型百年战争、玫瑰战争、西班牙王位继承)。
// 国君去世，没有儿女、或该继位的是幼主女主，又另有够格的血亲：王位空着，几家来争。
//   ① 站边(约一年，ThroneWarRules.rally_months)：照继承法该立的人坐着都城；本宗叔伯兄弟、外家一系的别国之君与他争，至多三家。
//      各家向城主开价(封邑、减税、教会免税)，城主看血缘、名分、兵力和价码跟人；邻国押注；
//   ② 交兵：坐着都城的先加冕。争不过的让位，别国之君可以拿钱弃权三十年；谈不拢的开战——本国的一家带着跟他的城另立旗号，
//      别国之君把跟他的城收到名下(见 ThroneWarSystem.War)；
//   ③ 定局：一家得位、两国共主、分国、赎买弃权。得位的人兑现应下的价码，兑现一桩王权弱一分。输家的血亲宣称还在，后代可以再争。
// 只管自己做主的王国：帝国的皇位走选帝或议立，附庸与帝国成员照旧。数值在根目录 ThroneWarRules.json
public static partial class ThroneWarSystem
{
    // 站边拖过这么多个月还没定局(读旧档、人都没了)：作罢，照原来的继承顺序
    private const int StaleMonths = 24, MaxRecords = 12;

    private static ThroneWarRules Rules => ThroneWarRules.Config;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static Kingdom Realm(long id) => id < 0L ? null : World.world.kingdoms.get(id) is { } kingdom && Alive(kingdom) ? kingdom : null;
    private static City CityOf(long id) => id < 0L ? null : World.world.cities.get(id) is { } city && Alive(city) ? city : null;

    public static ThroneWarState Of(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().throne_war;

    public static List<ThroneWarRecord> Records(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().throne_war_records;

    // 管得着的国：自己做主的西方封建王国
    public static bool Applies(Kingdom kingdom) => Alive(kingdom) && !kingdom.IsEmpire() && !kingdom.IsInEmpire() &&
        kingdom.GetRegime()?.type == RegimeType.Feudalism && WesternRealm.Applies(kingdom) && FeudalVassalService.GetOverlord(kingdom) == null &&
        !AncientWarfareCompatibility.OwnsObject(kingdom);

    public static PersonView Person(ThroneClaimant claimant) =>
        claimant == null ? default : PersonView.Of(SpecificClanManager.getPerson(claimant.identity));

    public static ThroneClaimant Find(ThroneWarState state, long identity) => state?.claimants.FirstOrDefault(claimant => claimant.identity == identity);

    public static List<ThroneClaimant> Standing(ThroneWarState state) =>
        state.claimants.Where(claimant => claimant.state == ThroneClaimant.Standing).ToList();

    public static bool Foreign(ThroneClaimant claimant) => claimant.home >= 0L;

    // 站边到第几个月
    public static int Month(ThroneWarState state) => Date.getMonthsSince(state.since);

    #region 空位(EmpireCraftKingdomBehCheckKing)

    // 王位空着时调。返回 true：正在争位，这一轮不照常继承
    public static bool TryHandleVacancy(Kingdom kingdom)
    {
        ThroneWarState state = Of(kingdom);
        if (state != null) return state.stage == ThroneWarState.Rally;
        if (!Applies(kingdom) || kingdom.cities == null || kingdom.cities.Count < Rules.min_cities || kingdom.capital == null ||
            !EmpireCraftKingdomBehCheckKing.NeedSuccession(kingdom)) return false;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        PersonalClanIdentity dead = EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom);
        // 只管去世；废立、退位、被推翻的照旧
        if (dead == null || dead.is_alive || data.throne_war_checked == dead.id) return false;
        data.throne_war_checked = dead.id;
        if (data.throne_war_ended >= 0d && Date.getYearsSince(data.throne_war_ended) < Rules.cooldown_years ||
            kingdom.getWars().Any(war => war != null && !war.hasEnded())) return false;
        try
        {
            return Open(kingdom, dead);
        }
        catch (Exception exception)
        {
            data.throne_war = null;
            LogService.LogWarning($"[EmpireCraft][王位之争] {kingdom.GetKingdomName()} 没争起来: {exception}");
            return false;
        }
    }

    private static bool Open(Kingdom kingdom, PersonalClanIdentity dead)
    {
        PersonView heir = kingdom.GetHeirPerson();
        if (!heir.Alive) heir = EmpireCraftKingdomBehCheckHeir.ResolveHeir(kingdom, true, dead, false).heir;
        PersonalClanIdentity lawful = heir.Alive ? heir.Identity ?? heir.Body?.GetPersonalIdentity() : null;
        // 先君的子女(未成年的也算)：儿子在前，年长的在前。继承法只找到遗孀、外姓城主，或谁也没找到的，由子女自己的名分来争
        List<PersonalClanIdentity> children = (dead.children ?? new List<long>()).Select(SpecificClanManager.getPerson)
            .Where(child => child is { is_alive: true, disinherited: false } && !EmpireCraftKingdomBehCheckHeir.InJail(child))
            .OrderBy(child => child.birth_status).ThenByDescending(child => child.sex == ActorSex.Male).ThenByDescending(child => child.age).ThenBy(child => child.id).ToList();
        Dictionary<long, int> ancestors = EmpireCraftKingdomBehCheckHeir.Ancestors(dead);
        if (lawful == null || Consort(dead, lawful) || !Related(dead, lawful, ancestors)) lawful = children.FirstOrDefault();
        // 传子的国里子女还小、挑到了旁支头上：名分仍在子女，旁支来争(兄终弟及的国旁支才是该立的人)
        else if (children.Count > 0 && !Descends(lawful, dead) &&
                 KingdomExtension.ResolveHeirLawStart(kingdom.GetSuccessionLaw()) != EmpireHeirLawType.siblings) lawful = children[0];
        bool descendant = lawful != null && Descends(lawful, dead);
        if (!Rules.Contested(lawful != null, descendant, lawful?.sex == ActorSex.Male, lawful?.age ?? 0)) return false;

        var state = new ThroneWarState
        {
            since = World.world.getCurWorldTime(), stage_since = World.world.getCurWorldTime(), dead_identity = dead.id, dead_name = dead.name,
            capital = kingdom.capital.id, cities = kingdom.cities.Where(Alive).Select(city => city.id).ToList()
        };
        void Add(PersonalClanIdentity person, int kind, int blood, bool byLaw)
        {
            if (person == null || !person.is_alive || Find(state, person.id) != null) return;
            Kingdom home = KingdomRulers.RealmOf(PersonView.Of(person));
            if (home == kingdom) home = null;
            if (home != null && !MayPress(home, kingdom)) return;
            state.claimants.Add(new ThroneClaimant
            {
                identity = person.id, name = person.name, kind = kind, blood = blood, lawful = byLaw,
                designated = byLaw && kingdom.IsDesignatedHeir(person), home = home?.id ?? -1L, realm = home?.id ?? -1L
            });
        }
        if (lawful != null)
        {
            int kinship = EmpireCraftKingdomBehCheckHeir.Kinship(lawful, ancestors);
            Add(lawful, descendant ? ThroneClaimant.Direct : kinship < 99 ? ThroneClaimant.Agnate : ThroneClaimant.Cognate,
                kinship < 99 ? kinship : RoyalMarriageSystem.BloodDistance(dead, lawful, 8), true);
        }
        // 继承法立了旁支、先君却有子女在：子女也是一家
        if (!descendant && children.Count > 0) Add(children[0], ThroneClaimant.Direct, 1, false);
        // 先君的成年私生子：没有名分，凭血缘来争(见 WedlockSystem)
        if (WedlockSystem.Pretender(dead, Rules.adult_age) is { } natural) Add(natural, ThroneClaimant.Natural, 2, false);
        // 本宗一家：成年的叔伯兄弟里亲的在前，手里有城的在前；远支排在外家之后
        List<(PersonalClanIdentity person, int kinship)> house = EmpireCraftKingdomBehCheckHeir.CollateralPool(kingdom, dead)
            .Where(item => item.person.id != lawful?.id && item.person.age >= Rules.adult_age && !Descends(item.person, dead) &&
                           !Consort(dead, item.person) && !EmpireCraftKingdomBehCheckHeir.InJail(item.person))
            .OrderBy(item => item.kinship).ThenByDescending(item => CityLeaders.CityOf(PersonView.Of(item.person))?.kingdom == kingdom)
            .ThenByDescending(item => PersonView.Of(item.person).Renown).ThenBy(item => item.person.id).ToList();
        if (house.Count > 0 && house[0].kinship < 99) Add(house[0].person, ThroneClaimant.Agnate, house[0].kinship, false);
        // 外家：够得着的别国之君，血缘近的在前；娶了本家女子的，凭妻子的血缘来争
        foreach ((PersonalClanIdentity person, int distance) in RoyalMarriageSystem.Cognates(dead, Rules.blood_steps, true))
        {
            if (state.claimants.Count >= Rules.most_claimants) break;
            if (Abroad(kingdom, person)) Add(person, ThroneClaimant.Cognate, distance, false);
            else if (person.sex == ActorSex.Female && person.lover.identity > 0 && SpecificClanManager.getPerson(person.lover.identity) is { } husband &&
                     Abroad(kingdom, husband)) Add(husband, ThroneClaimant.Cognate, distance + 1, false);
        }
        if (house.Count > 0 && state.claimants.Count < Rules.most_claimants) Add(house[0].person, ThroneClaimant.Agnate, house[0].kinship, false);
        if (state.claimants.Count < 2) return false;
        state.incumbent = (state.claimants.FirstOrDefault(claimant => claimant.lawful) ??
                           state.claimants.OrderBy(Foreign).ThenBy(claimant => claimant.blood).First()).identity;
        foreach (City city in kingdom.cities.Where(city => Alive(city) && city.id != state.capital))
            state.lords.Add(new ThroneLord { city = city.id, want = ThroneWarRules.Want(state.claimants.Any(claimant => SameHouse(city, claimant)), city.id) });
        Bet(kingdom, state);
        kingdom.GetOrCreate().throne_war = state;
        // 本国的储位先空着，免得别处照旧储君即位
        kingdom.RemoveHeir();
        string names = string.Join(LM.Get("list_separator"), state.claimants.Select(claimant => claimant.name));
        Tell(kingdom, "throne_war_opened", kingdom.GetKingdomName(), state.dead_name, names);
        LogService.LogInfo($"[EmpireCraft][王位之争] {kingdom.GetKingdomName()} {state.dead_name} 去世，{names} 争位");
        return true;
    }

    // 成年的别国之君
    private static bool Abroad(Kingdom kingdom, PersonalClanIdentity person) => person.is_alive && person.age >= Rules.adult_age &&
        KingdomRulers.RealmOf(PersonView.Of(person)) is { } home && home != kingdom;

    // 先君的血亲或同宗。继承法一个血亲都找不到时会从城主里立一位，那种人没有名分来争
    private static bool Related(PersonalClanIdentity dead, PersonalClanIdentity person, Dictionary<long, int> ancestors) =>
        EmpireCraftKingdomBehCheckHeir.Kinship(person, ancestors) < 99 || SpecificClanManager.SameLineage(person._specificClan, dead._specificClan) ||
        RoyalMarriageSystem.Cognates(dead, 6, true).Any(item => item.person.id == person.id);

    // 先君的配偶：不是血亲，自己没有名分
    private static bool Consort(PersonalClanIdentity dead, PersonalClanIdentity person) => dead.lover.identity == person.id || person.lover.identity == dead.id ||
        dead.concubines?.Any(pair => pair.identity == person.id) == true ||
        (dead.children ?? new List<long>()).Select(SpecificClanManager.getPerson).Any(child => child != null && (child.father == person.id || child.mother == person.id));

    private static bool Descends(PersonalClanIdentity person, PersonalClanIdentity dead)
    {
        PersonalClanIdentity current = person;
        for (int up = 0; current != null && up < 3; up++)
        {
            if (current.father == dead.id || current.mother == dead.id) return true;
            current = current.father > 0 ? SpecificClanManager.getPerson(current.father) : null;
        }
        return false;
    }

    // 别国之君来不来得了：自己做主、行共主那一套、没到兼领上限、没立约弃权、离得近
    private static bool MayPress(Kingdom home, Kingdom target) => Alive(home) && !home.IsEmpire() && !home.IsInEmpire() &&
        PersonalUnionService.IsUnionRegime(home) && FeudalVassalService.GetOverlord(home) == null &&
        !PersonalUnionService.IsAtFeudalRealmLimit(home.RulerPerson()) && !ClaimRenunciation.Binds(home, target) &&
        RoyalMarriageSystem.Nearby(home, target);

    private static bool SameHouse(City city, ThroneClaimant claimant)
    {
        SpecificClan house = city.LeaderPerson().Identity?._specificClan;
        SpecificClan royal = SpecificClanManager.getPerson(claimant.identity)?._specificClan;
        return house != null && royal != null && SpecificClanManager.SameLineage(house, royal);
    }

    // 邻国押注：盟国、姻亲帮别国之君；跟那位别国之君不对付的、与本国交好的帮坐着都城的一家
    private static void Bet(Kingdom kingdom, ThroneWarState state)
    {
        ThroneClaimant seated = Find(state, state.incumbent);
        List<ThroneClaimant> outsiders = state.claimants.Where(claimant => Foreign(claimant) && claimant != seated).ToList();
        foreach (Kingdom other in World.world.kingdoms.list.ToList())
        {
            if (!Alive(other) || other == kingdom || state.claimants.Any(claimant => claimant.home == other.id) || other.IsInEmpire() && !other.IsEmpire() ||
                !other.HasRulerPerson() || !WesternRealm.Applies(other) || FeudalVassalService.GetOverlord(other) != null ||
                !RoyalMarriageSystem.Nearby(other, kingdom) || other.getWars().Any(war => war != null && !war.hasEnded()) ||
                UnityEngine.Random.value >= Rules.backer_chance) continue;
            ThroneClaimant pick = outsiders.FirstOrDefault(claimant => Friendly(other, Realm(claimant.home)));
            if (pick == null && (outsiders.Any(claimant => Opinion(other, Realm(claimant.home)) <= -20) || Friendly(other, kingdom))) pick = seated;
            if (pick != null && pick.backers.Count < Rules.most_backers) pick.backers.Add(other.id);
        }
    }

    private static int Opinion(Kingdom from, Kingdom to) => from == null || to == null ? 0 : World.world?.diplomacy?.getOpinion(from, to)?.total ?? 0;

    private static bool Friendly(Kingdom a, Kingdom b) => a != null && b != null &&
        (RoyalMarriageSystem.Allied(a, b) || a.hasAlliance() && b.hasAlliance() && a.getAlliance() == b.getAlliance());

    #endregion

    #region 每月推进(RoyalHouseSystem.Tick)

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            if (data.throne_war == null && data.throne_bid == null) continue;
            try
            {
                if (data.throne_bid != null) CheckBid(kingdom, data);
                if (data.throne_war != null) Step(kingdom, data.throne_war);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][王位之争] {kingdom.GetKingdomName()} 推进失败: {exception}");
                // 站边期出错不能让王位一直空着：作罢，照常继承
                if (data.throne_war?.stage == ThroneWarState.Rally) data.throne_war = null;
            }
        }
    }

    private static void Step(Kingdom kingdom, ThroneWarState state)
    {
        if (state.stage == ThroneWarState.War)
        {
            StepWar(kingdom, state);
            return;
        }
        // 别处已立了国君(神力、剧本)，或改了政体、入了帝国：作罢
        if (kingdom.HasRulerPerson() || !Applies(kingdom) || Month(state) >= StaleMonths)
        {
            kingdom.GetOrCreate().throne_war = null;
            return;
        }
        if (!Sift(kingdom, state)) return;
        Haggle(kingdom, state);
        if (Month(state) >= Rules.rally_months) Conclude(kingdom, state);
    }

    // 身故、失国的剔掉；只剩一家就直接即位。返回 false：争位已了
    private static bool Sift(Kingdom kingdom, ThroneWarState state)
    {
        foreach (ThroneClaimant claimant in Standing(state))
        {
            PersonView person = Person(claimant);
            if (!person.Alive) claimant.state = ThroneClaimant.Dead;
            else if (Foreign(claimant) && !KingdomRulers.IsRulerOf(person, Realm(claimant.home))) claimant.state = ThroneClaimant.Yielded;
        }
        List<ThroneClaimant> left = Standing(state);
        if (left.Count == 0)
        {
            kingdom.GetOrCreate().throne_war = null;
            return false;
        }
        if (left.All(claimant => claimant.identity != state.incumbent))
            state.incumbent = left.OrderBy(Foreign).ThenBy(claimant => claimant.blood).First().identity;
        if (left.Count > 1) return true;
        Conclude(kingdom, state);
        return false;
    }

    // 各家开价，城主重新掂量跟谁
    private static void Haggle(Kingdom kingdom, ThroneWarState state)
    {
        List<ThroneClaimant> left = Standing(state);
        foreach (ThroneClaimant claimant in left)
        {
            // 坐着都城的一家自恃名分，开价没那么勤
            if (UnityEngine.Random.value >= Rules.offer_chance * (claimant.identity == state.incumbent ? Rules.seated_offers : 1f)) continue;
            ThroneLord target = state.lords.Where(lord => lord.want != ThroneWarRules.Kin && !lord.offers.Contains(claimant.identity) && lord.side != claimant.identity &&
                                                          CityOf(lord.city)?.kingdom == kingdom)
                .OrderBy(lord => lord.side >= 0L).ThenByDescending(lord => Lean(kingdom, state, lord, claimant)).FirstOrDefault();
            target?.offers.Add(claimant.identity);
        }
        int month = Month(state);
        foreach (ThroneLord lord in state.lords)
        {
            City city = CityOf(lord.city);
            if (city == null || city.kingdom != kingdom) continue;
            ThroneClaimant own = left.FirstOrDefault(claimant => city.LeaderPerson().Identity?.id == claimant.identity);
            if (own != null)
            {
                lord.side = own.identity;
                continue;
            }
            int side = Rules.Side(left.Select(claimant => Lean(kingdom, state, lord, claimant)).ToList(), month);
            lord.side = side < 0 ? -1L : left[side].identity;
        }
    }

    #endregion

    #region 掂量

    public static List<City> Followers(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant)
    {
        IEnumerable<long> ids = state.lords.Where(lord => lord.side == claimant.identity).Select(lord => lord.city);
        if (claimant.identity == state.incumbent) ids = ids.Append(state.capital);
        return ids.Select(CityOf).Where(city => city != null && (state.stage == ThroneWarState.War || city.kingdom == kingdom)).ToList();
    }

    // 争位者拿得出多少兵：跟他的城按户数分本国的兵；别国之君另加本国的几成；押注的邻国再加几成
    public static float Force(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant)
    {
        float force = claimant.backers.Select(Realm).Where(Alive).Sum(WarSituation.SideWarriors) * Rules.commit_backer;
        Kingdom home = Realm(claimant.home);
        if (home != null) force += WarSituation.SideWarriors(home) * Rules.commit_foreign;
        if (state.stage == ThroneWarState.War)
        {
            Kingdom own = claimant.identity == state.incumbent ? kingdom : home == null ? Realm(claimant.realm) : null;
            return force + (own == null ? 0f : WarSituation.SideWarriors(own));
        }
        int total = Math.Max(1, kingdom.cities.Where(Alive).Sum(city => CityPopulationSystem.Households(city)));
        int mine = Followers(kingdom, state, claimant).Sum(city => CityPopulationSystem.Households(city));
        // 刚打完仗、还没成军的国也分得出高下：每户至少算一点
        return force + Math.Max(WarSituation.SideWarriors(kingdom), total * 0.02f) * mine / total;
    }

    // 六样筹码，各 0～3 点：血缘、名分、成年、教廷、兵力、城主
    public static int[] Merits(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant)
    {
        PersonView person = Person(claimant);
        float most = state.claimants.Where(other => other.state == ThroneClaimant.Standing).Select(other => Force(kingdom, state, other)).DefaultIfEmpty(0f).Max();
        int followed = Followers(kingdom, state, claimant).Count;
        return new[]
        {
            ThroneWarRules.Blood(claimant.kind == ThroneClaimant.Direct, claimant.blood),
            ThroneWarRules.Will(claimant.lawful, claimant.designated),
            Rules.Grown(person.Male, person.Age),
            Faith(kingdom, claimant),
            ThroneWarRules.Might(Force(kingdom, state, claimant), most),
            followed == 0 ? 0 : Math.Min(3, 1 + followed * 3 / Math.Max(1, state.cities.Count))
        };
    }

    private static int Faith(Kingdom kingdom, ThroneClaimant claimant)
    {
        Kingdom home = Realm(claimant.home);
        Religion faith = kingdom.religion;
        bool same = home == null || faith == null || home.religion == faith;
        Kingdom see = faith == null ? null : PapacySystem.Papacy(faith);
        return ThroneWarRules.Faith(same, see == null || see == kingdom ? claimant.lawful : home == null ? claimant.lawful : see == home || Opinion(see, home) >= 20);
    }

    public static float Lean(Kingdom kingdom, ThroneWarState state, ThroneLord lord, ThroneClaimant claimant)
    {
        PersonView person = Person(claimant);
        City city = CityOf(lord.city);
        float most = state.claimants.Where(other => other.state == ThroneClaimant.Standing).Select(other => Force(kingdom, state, other)).DefaultIfEmpty(0f).Max();
        float lean = Rules.Lean(ThroneWarRules.Blood(claimant.kind == ThroneClaimant.Direct, claimant.blood), ThroneWarRules.Will(claimant.lawful, claimant.designated),
            Rules.Grown(person.Male, person.Age), Faith(kingdom, claimant), ThroneWarRules.Might(Force(kingdom, state, claimant), most),
            lord.offers.Contains(claimant.identity), city != null && SameHouse(city, claimant), lord.want == ThroneWarRules.Church);
        Kingdom home = Realm(claimant.home);
        // 挨着那位别国之君的城，跟他更便当
        if (home != null && city?.neighbours_kingdoms != null && city.neighbours_kingdoms.Contains(home)) lean += Rules.friend_weight;
        // 各人性情有别(按城与人定死，不每月变)
        return lean + Math.Abs((lord.city * 31L + claimant.identity * 17L) % 100L) / 100f * Rules.taste_weight;
    }

    public static float[] Odds(Kingdom kingdom, ThroneWarState state, IReadOnlyList<ThroneClaimant> left) =>
        ThroneWarRules.Odds(left.Select(claimant => Force(kingdom, state, claimant)).ToList());

    #endregion

    private static void Tell(Kingdom realm, string key, params object[] args) =>
        TranslateHelper.LogEventMessage(string.Format(LM.Get(key), args), realm);

    private static void Record(Kingdom kingdom, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        List<ThroneWarRecord> records = kingdom.GetOrCreate().throne_war_records ??= new List<ThroneWarRecord>();
        records.Insert(0, new ThroneWarRecord { at = World.world.getCurWorldTime(), text = text });
        if (records.Count > MaxRecords) records.RemoveRange(MaxRecords, records.Count - MaxRecords);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][王位之争] {text}");
    }
}
