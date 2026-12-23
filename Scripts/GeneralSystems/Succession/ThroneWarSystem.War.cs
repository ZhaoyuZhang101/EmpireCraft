using System;
using System.Collections.Generic;
using System.Linq;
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

// 王位之争·交兵与定局：站边期满谁让谁打、开战、每月看打到哪、收场、兑现价码
public static partial class ThroneWarSystem
{
    // 正在开王位之争的仗(HolyRomanSystem.ContainedWar：不拉姻亲、不扩附庸、不升级；帮谁的邻国由这里自己拉进来)
    public static bool Declaring { get; private set; }

    #region 站边期满

    private static void Conclude(Kingdom kingdom, ThroneWarState state)
    {
        ThroneClaimant seated = Find(state, state.incumbent);
        // 兵力压倒坐着都城的一家：不战而让，换他进都城
        ThroneClaimant strongest = Standing(state).Where(claimant => claimant != seated)
            .OrderByDescending(claimant => Force(kingdom, state, claimant)).FirstOrDefault();
        if (strongest != null && Course(kingdom, state, strongest, seated) == ThroneWarRules.Triumph)
        {
            seated.state = ThroneClaimant.Yielded;
            Record(kingdom, "throne_war_gave_way", seated.name, strongest.name);
            seated = strongest;
            state.incumbent = seated.identity;
        }
        var courses = Standing(state).Where(claimant => claimant != seated)
            .Select(claimant => (claimant, course: Course(kingdom, state, claimant, seated))).ToList();
        if (!Enthrone(kingdom, Person(seated)))
        {
            // 坐不上(在押、落脚处没了……)：剔掉他，下个月再看余下的
            seated.state = ThroneClaimant.Dead;
            LogService.LogInfo($"[EmpireCraft][王位之争] {kingdom.GetKingdomName()} {seated.name} 没能即位");
            return;
        }
        seated.realm = Foreign(seated) ? seated.home : kingdom.id;
        state.stage = ThroneWarState.War;
        state.stage_since = World.world.getCurWorldTime();
        foreach ((ThroneClaimant claimant, int course) in courses)
        {
            Kingdom home = Realm(claimant.home);
            if (course == ThroneWarRules.Buyout && home != null)
            {
                BuyOut(kingdom, claimant, home);
                continue;
            }
            if (course == ThroneWarRules.Yield || !Rise(kingdom, state, claimant))
            {
                claimant.state = ThroneClaimant.Yielded;
                Record(kingdom, "throne_war_gave_way", claimant.name, seated.name);
            }
        }
        TryClose(kingdom, state);
    }

    private static int Course(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant, ThroneClaimant seated) =>
        Rules.Course(Force(kingdom, state, claimant), Force(kingdom, state, seated), Foreign(claimant), Followers(kingdom, state, claimant).Count > 0);

    // 加冕：别国之君兼领，本国的人离了原来的位子进都城
    private static bool Enthrone(Kingdom kingdom, PersonView person)
    {
        if (!person.Alive || !Alive(kingdom)) return false;
        PersonalClanIdentity identity = person.Identity ?? person.Body?.GetPersonalIdentity();
        PersonView Now() => identity != null ? PersonView.Of(identity) : person;
        if (KingdomRulers.IsRulerOf(person, kingdom)) return true;
        Kingdom home = KingdomRulers.RealmOf(person);
        if (home != null && home != kingdom)
        {
            PersonalUnionService.CrownInUnion(kingdom, person);
            return KingdomRulers.IsRulerOf(Now(), kingdom);
        }
        if (kingdom.HasRulerPerson()) KingdomRulers.Vacate(kingdom);
        person = Now();
        Actor body = person.Body;
        bool fresh = false;
        // 君主要实体的世界里，族谱里的人这时落成
        if (body == null && !KingdomRulers.DataMode(kingdom)) body = PersonRef.Take(identity, actor => !actor.isRekt() && actor.isAlive(), out fresh);
        if (body == null && !KingdomRulers.DataMode(kingdom)) return false;
        KingdomFounding.Crown(kingdom, body != null ? PersonView.Of(body) : person, kingdom.capital);
        bool seated = KingdomRulers.IsRulerOf(Now(), kingdom);
        if (!seated && body != null) PersonRef.Release(body, fresh);
        return seated;
    }

    // 起兵：本国的一家带着跟他的城自立旗号，别国之君把跟他的城收到名下；邻国照押注的参战
    private static bool Rise(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant)
    {
        if (DiplomacyLaws.WarBlocked) return false;
        List<City> cities = Followers(kingdom, state, claimant).Where(city => city.kingdom == kingdom && city != kingdom.capital).ToList();
        PersonView person = Person(claimant);
        Kingdom realm = Realm(claimant.home);
        // 一人不能两头起兵：已在别处自立为君的(先君兼领几国，几国一起空了位)，这一国就让了
        if (realm == null && KingdomRulers.RealmOf(person) is { } elsewhere && elsewhere != kingdom) return false;
        if (realm == null)
        {
            City seat = cities.FirstOrDefault(city => city.LeaderPerson().Identity?.id == claimant.identity) ??
                        cities.OrderByDescending(city => CityPopulationSystem.Households(city)).FirstOrDefault();
            if (seat == null || !person.Alive) return false;
            realm = KingdomFounding.Found(seat, person);
            if (!Alive(realm) || realm == kingdom) return false;
            // 立国时换了别人出面(他本人不合用)：不算他的兵
            if (!KingdomRulers.IsRulerOf(Person(claimant), realm))
            {
                Return(kingdom, state, realm, null);
                return false;
            }
        }
        else if (kingdom.hasAlliance() && realm.hasAlliance() && kingdom.getAlliance() == realm.getAlliance()) kingdom.getAlliance().leave(kingdom);
        foreach (City city in cities)
            if (city.kingdom == kingdom) city.joinAnotherKingdom(realm);
        War war;
        Declaring = true;
        try
        {
            war = World.world.diplomacy.startWar(realm, kingdom, WarTypeLibrary.normal);
            if (war?.data != null) war.SetEmpireWarType(EmpireWarType.王位之争);
        }
        finally
        {
            Declaring = false;
        }
        if (war?.data == null)
        {
            Return(kingdom, state, realm, null);
            return false;
        }
        war.data.name = string.Format(LM.Get("throne_war_name"), kingdom.GetKingdomName());
        claimant.realm = realm.id;
        claimant.war = war.data.id;
        claimant.start_held = Held(state, realm, war);
        realm.GetOrCreate().throne_bid = new ThroneBid
        {
            target = kingdom.id, identity = claimant.identity, capital = state.capital, name = kingdom.data.name, cities = state.cities.ToList()
        };
        foreach (Kingdom backer in claimant.backers.Select(Realm))
            if (Free(backer, war)) war.joinAttackers(backer);
        foreach (Kingdom backer in Find(state, state.incumbent).backers.Select(Realm))
            if (Free(backer, war)) war.joinDefenders(backer);
        Tell(kingdom, "throne_war_risen", claimant.name, cities.Count, kingdom.GetKingdomName());
        LogService.LogInfo($"[EmpireCraft][王位之争] {claimant.name} 以 {realm.GetKingdomName()} 起兵争 {kingdom.GetKingdomName()}，带 {cities.Count} 城");
        return true;
    }

    private static bool Free(Kingdom backer, War war) => Alive(backer) && !war.hasKingdom(backer) && !backer.getWars().Any(other => other != null && !other.hasEnded());

    private static void BuyOut(Kingdom kingdom, ThroneClaimant claimant, Kingdom home)
    {
        claimant.state = ThroneClaimant.Bought;
        WarReparationsSystem.Impose(kingdom, home);
        ClaimRenunciation.Impose(home, kingdom);
        Record(kingdom, "throne_war_bought", claimant.name, kingdom.GetKingdomName(), ClaimRenunciation.Years);
    }

    #endregion

    #region 打到哪了

    private static War WarOf(ThroneClaimant claimant) =>
        claimant.war < 0L ? null : World.world.wars.get(claimant.war) is { } war && war.data != null && !war.hasEnded() ? war : null;

    // 他那边握着争位开始时本国几成的城
    private static float Held(ThroneWarState state, Kingdom realm, War war) => state.cities.Count == 0 ? 0f :
        state.cities.Select(CityOf).Count(city => city != null && (city.kingdom == realm || war != null && war._list_attackers.Contains(city.kingdom))) /
        (float)state.cities.Count;

    // 战争收场(WarPatch.end_war)：城的归属这时不好动，记下胜负，由每月推进收场
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || war.GetEmpireWarType() != EmpireWarType.王位之争) return;
        ThroneClaimant claimant = Of(war.getMainDefender())?.claimants.FirstOrDefault(item => item.war == war.data.id);
        if (claimant != null) claimant.verdict = (int)winner;
    }

    private static void StepWar(Kingdom kingdom, ThroneWarState state)
    {
        // 打着打着入了帝国、改了共和：各守现状
        PersonView ruler = kingdom.RulerPerson();
        ThroneClaimant seated = Find(state, state.incumbent);
        // 坐着都城的人死了：继位的接着打
        if (ruler.Alive && ruler.Identity != null && seated != null && ruler.Identity.id != seated.identity) Hand(state, seated, ruler);
        foreach (ThroneClaimant claimant in Standing(state).Where(claimant => claimant.identity != state.incumbent).ToList())
        {
            Kingdom realm = Realm(claimant.realm);
            if (realm != null && !Person(claimant).Alive)
            {
                // 争位者死在军中：别国之君由他的后继者接着争；本国的一家也由继位的人接着争，没有人继就散了
                PersonView next = realm.RulerPerson();
                if (next.Alive && next.Identity != null) Hand(state, claimant, next);
            }
            if (claimant.verdict < 0)
            {
                War war = WarOf(claimant);
                int progress = war == null ? ThroneWarRules.Lost : Rules.Progress(Held(state, realm, war), claimant.start_held,
                    CityOf(state.capital) is { } capital && realm != null && war._list_attackers.Contains(capital.kingdom),
                    realm != null && realm.cities.Count > 0, Foreign(claimant), WarSituation.WarYears(war));
                if (progress == ThroneWarRules.Undecided) continue;
                WarWinner winner = progress == ThroneWarRules.Won ? WarWinner.Attackers : progress == ThroneWarRules.Lost ? WarWinner.Defenders : WarWinner.Peace;
                if (war != null) World.world.wars.endWar(war, winner);
                claimant.verdict = (int)winner;
            }
            else if (WarOf(claimant) is { } still) World.world.wars.endWar(still, (WarWinner)claimant.verdict);
            Settle(kingdom, state, claimant, (WarWinner)claimant.verdict);
        }
        TryClose(kingdom, state);
    }

    private static void Hand(ThroneWarState state, ThroneClaimant claimant, PersonView next)
    {
        long before = claimant.identity;
        if (before == next.Identity.id) return;
        if (Find(state, next.Identity.id) is { } known)
        {
            if (known.state == ThroneClaimant.Standing)
            {
                // 正起兵来争的人自己继了位：不用再打，算他得位
                if (state.incumbent == before) known.verdict = (int)WarWinner.Attackers;
                return;
            }
            // 先前让过位、弃过权的人如今接了班：旧的一条不留，由这一条接着
            state.claimants.Remove(known);
        }
        claimant.identity = next.Identity.id;
        claimant.name = next.Name;
        if (state.incumbent == before) state.incumbent = claimant.identity;
        foreach (ThroneLord lord in state.lords)
        {
            if (lord.side == before) lord.side = claimant.identity;
            if (lord.offers.Remove(before)) lord.offers.Add(claimant.identity);
        }
    }

    #endregion

    #region 定局

    private static void Settle(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant, WarWinner winner)
    {
        Kingdom realm = Realm(claimant.realm);
        War war = World.world.wars.get(claimant.war);
        float held = Held(state, realm, war);
        if (realm != null) realm.GetOrCreate().throne_bid = null;
        PersonView person = Person(claimant);
        ThroneClaimant seated = Find(state, state.incumbent);
        if (winner == WarWinner.Attackers && person.Alive && Crown(kingdom, state, claimant, realm, war)) return;
        if (winner == WarWinner.Peace && realm != null && held > 0f && (!Foreign(claimant) || held >= Rules.keep_share))
        {
            // 分国：各据所得之城
            claimant.state = ThroneClaimant.Parted;
            Record(kingdom, "throne_war_parted", kingdom.GetKingdomName(), seated?.name ?? "", claimant.name);
            return;
        }
        Return(kingdom, state, realm, war);
        if (winner == WarWinner.Peace && Foreign(claimant) && realm != null)
        {
            BuyOut(kingdom, claimant, realm);
            return;
        }
        claimant.state = ThroneClaimant.Beaten;
        Record(kingdom, "throne_war_beaten", claimant.name, seated?.name ?? "");
    }

    // 得位：旧君退下，他进都城；本国的一家连人带城并回来，别国之君两国共主、收来的城还给本国
    private static bool Crown(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant, Kingdom realm, War war)
    {
        ThroneClaimant former = Find(state, state.incumbent);
        bool foreign = Foreign(claimant);
        PersonView person = Person(claimant);
        bool crowned;
        if (foreign) crowned = Enthrone(kingdom, person);
        else
        {
            if (kingdom.HasRulerPerson()) KingdomRulers.Vacate(kingdom);
            // 他眼下是自立那一国之君：离了那边来即位(见 KingdomFounding.Crown)
            KingdomFounding.Crown(kingdom, person, kingdom.capital);
            crowned = KingdomRulers.IsRulerOf(Person(claimant), kingdom);
        }
        if (!crowned)
        {
            LogService.LogWarning($"[EmpireCraft][王位之争] {claimant.name} 打赢了却没能即 {kingdom.GetKingdomName()} 之位");
            return false;
        }
        if (former != null) former.state = ThroneClaimant.Beaten;
        claimant.state = ThroneClaimant.Standing;
        claimant.war = -1L;
        state.incumbent = claimant.identity;
        Return(kingdom, state, realm, war);
        Record(kingdom, foreign ? "throne_war_union" : "throne_war_won", claimant.name, kingdom.GetKingdomName(), former?.name ?? "");
        return true;
    }

    // 争位开始时是本国的城、眼下在他那边手里的，收回本国；自立的那一国并回来
    private static void Return(Kingdom kingdom, ThroneWarState state, Kingdom realm, War war)
    {
        var side = new HashSet<Kingdom>();
        if (realm != null) side.Add(realm);
        if (war?.data != null) side.UnionWith(war._list_attackers.Where(member => member != null));
        side.Remove(kingdom);
        bool own = realm != null && state.claimants.All(claimant => claimant.home != realm.id);
        foreach (City city in state.cities.Select(CityOf).ToList())
            if (city != null && side.Contains(city.kingdom)) city.joinAnotherKingdom(kingdom);
        if (!own) return;
        foreach (City city in realm.cities.ToList())
            if (Alive(city) && city.kingdom == realm) city.joinAnotherKingdom(kingdom);
    }

    // 别家都有了下落：得位的兑现价码，了结
    private static void TryClose(Kingdom kingdom, ThroneWarState state)
    {
        if (Standing(state).Any(claimant => claimant.identity != state.incumbent)) return;
        ThroneClaimant winner = Find(state, state.incumbent);
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.throne_war = null;
        data.throne_war_ended = World.world.getCurWorldTime();
        if (winner == null) return;
        winner.state = ThroneClaimant.Crowned;
        int kept = Fulfil(kingdom, state, winner);
        Record(kingdom, "throne_war_closed", winner.name, kingdom.GetKingdomName(), kept);
    }

    private static int Fulfil(Kingdom kingdom, ThroneWarState state, ThroneClaimant winner)
    {
        int kept = 0;
        foreach (ThroneLord lord in state.lords.Where(lord => lord.side == winner.identity && lord.offers.Contains(winner.identity)))
        {
            City city = CityOf(lord.city);
            if (city == null || city.kingdom != kingdom || city == kingdom.capital) continue;
            CityExtension.CityExtraData data = city.GetOrCreate();
            if (lord.want == ThroneWarRules.Title)
            {
                // 封邑：旁边一座没跟对人的城，从此听他的(王权回升后国王会逐座收回，见 RoyalPower.Recover)
                City fief = city.neighbours_cities?.ToList().FirstOrDefault(near => Alive(near) && near.kingdom == kingdom && near != kingdom.capital &&
                    near != city && RoyalPower.SeatOf(near) == near && RoyalPower.Holdings(near).Count == 1 &&
                    state.lords.All(other => other.city != near.id || other.side != winner.identity));
                if (fief == null || RoyalPower.SeatOf(city) != city) continue;
                fief.GetOrCreate().fief_over = city.id;
            }
            else
            {
                data.throne_charter = lord.want;
                data.throne_charter_by = kingdom.id;
                data.throne_charter_until = World.world.getCurWorldTime() + Rules.charter_years * 60d;
            }
            kept++;
        }
        if (kept > 0) RoyalPower.Shift(kingdom, -Rules.promise_power * kept);
        return kept;
    }

    // 特许之城的税收几成(TreasurySystem 收税时乘上)；到期、换了主人就不作数
    public static float CharterFactor(City city)
    {
        CityExtension.CityExtraData data = city?.data == null ? null : city.GetOrCreate();
        if (data == null || string.IsNullOrEmpty(data.throne_charter)) return 1f;
        return data.throne_charter_by == city.kingdom?.id && World.world.getCurWorldTime() < data.throne_charter_until ? Rules.TaxFactor(data.throne_charter) : 1f;
    }

    // 争的那一国先亡了(城全被他打下)：本国的一家接着用它的国号；别国之君把那块地另立一国兼领
    private static void CheckBid(Kingdom realm, KingdomExtension.KingdomExtraData data)
    {
        ThroneBid bid = data.throne_bid;
        Kingdom target = Realm(bid.target);
        if (target != null)
        {
            ThroneClaimant claimant = Of(target)?.claimants.FirstOrDefault(item => item.realm == realm.id && item.state == ThroneClaimant.Standing);
            if (claimant == null) data.throne_bid = null;
            return;
        }
        data.throne_bid = null;
        City capital = CityOf(bid.capital);
        if (capital == null || capital.kingdom != realm || !realm.HasRulerPerson()) return;
        // 他只带着争来的城：就是那一国的新君
        if (realm.cities.All(city => city == null || bid.cities.Contains(city.id)))
        {
            realm.setName(bid.name);
            if (realm.capital != capital) realm.setCapital(capital);
            data.throne_war_ended = World.world.getCurWorldTime();
            Record(realm, "throne_war_won_all", realm.RulerPerson().Name, bid.name);
            return;
        }
        Kingdom union = SecessionGate.Sanctioned(() => KingdomFounding.FoundInUnion(capital, realm.RulerPerson()));
        if (!Alive(union)) return;
        foreach (City city in bid.cities.Select(CityOf).ToList())
            if (city != null && city.kingdom == realm) city.joinAnotherKingdom(union);
        union.SetRegimeType(RegimeType.Feudalism);
        union.LoadRegime();
        union.setName(bid.name);
        PersonalUnionService.CrownInUnion(union, realm.RulerPerson());
        union.GetOrCreate().throne_war_ended = World.world.getCurWorldTime();
        Record(union, "throne_war_union", realm.RulerPerson().Name, bid.name, "");
    }

    #endregion

    #region 神力

    // 加冕：这一家得位，余者让位，仗就此打完
    public static bool Decree(Kingdom kingdom, long identity)
    {
        ThroneWarState state = Of(kingdom);
        ThroneClaimant chosen = Find(state, identity);
        if (chosen == null || chosen.state != ThroneClaimant.Standing || !Person(chosen).Alive) return false;
        if (state.stage == ThroneWarState.Rally)
        {
            foreach (ThroneClaimant other in Standing(state))
                if (other != chosen) other.state = ThroneClaimant.Yielded;
            state.incumbent = identity;
            Conclude(kingdom, state);
            return true;
        }
        if (identity != state.incumbent) End(kingdom, state, chosen, WarWinner.Attackers);
        foreach (ThroneClaimant other in Standing(state).Where(other => other.identity != state.incumbent).ToList()) End(kingdom, state, other, WarWinner.Defenders);
        TryClose(kingdom, state);
        return true;
    }

    // 判其弃权：退出争位；别国之君三十年内不得再提
    public static bool Bar(Kingdom kingdom, long identity)
    {
        ThroneWarState state = Of(kingdom);
        ThroneClaimant barred = Find(state, identity);
        if (barred == null || barred.state != ThroneClaimant.Standing || state.stage == ThroneWarState.War && identity == state.incumbent) return false;
        if (state.stage == ThroneWarState.War) End(kingdom, state, barred, WarWinner.Defenders);
        barred.state = ThroneClaimant.Barred;
        Kingdom home = Realm(barred.home);
        if (home != null) ClaimRenunciation.Impose(home, kingdom);
        Record(kingdom, "throne_war_barred", barred.name, kingdom.GetKingdomName());
        if (state.stage == ThroneWarState.War) TryClose(kingdom, state);
        else Sift(kingdom, state);
        return true;
    }

    private static void End(Kingdom kingdom, ThroneWarState state, ThroneClaimant claimant, WarWinner winner)
    {
        if (WarOf(claimant) is { } war) World.world.wars.endWar(war, winner);
        claimant.verdict = (int)winner;
        Settle(kingdom, state, claimant, winner);
    }

    #endregion
}
