using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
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

using Kind = ModernEmpireRules.Kind;

// 近代三种帝国(只在西方；数值见 ModernEmpireRules.json)。推行近代政体后的国家称帝只走这里，不再看兼有几国、加冕，也不占东西帝号名额；
// 中世纪已经称帝的近代化后帝号保留(见 WesternThroneRules.Entitled)。
//   · 公民投票(法兰西式)：共和国对外大胜后，声望最高的将领或革命后上台的元首夺权，公民投票通过即自行加冕；
//     占来的异族之地立为附庸王国，交给亲族；大败或丢了都城就退位，旧王室复位，没有旧王室的改共和。
//   · 诸邦推举(德意志式)：同民族最强的君主国对外大胜，同民族诸国推举它的国王为皇帝，各邦保留君主；大败后各邦君主一同退位，改共和。
//   · 王朝(奥匈式，接 WesternTitles.YearlyDynasties)：头一回大败、最大的异族成员国离心，那一国升为平起平坐的王国，同奉一君，
//     国号合称；再大败或皇室绝嗣，异族各自独立。
// 胜负在战争收场时记在国上(OnWarEnded)，善后留到下个月做(Monthly)，称帝每年查一次(Yearly)。
public static class ModernEmpires
{
    private static ModernEmpireRules Rules => ModernEmpireRules.Config;

    public static Kind KindOf(Empire empire) => (Kind)(empire?.data?.modern_empire?.kind ?? 0);

    private static ModernEmpireState StateOf(Empire empire) => empire.data.modern_empire ??= new ModernEmpireState();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    private static bool Alive(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom);

    private static string CultureOf(Kingdom kingdom) => CultureService.GetRealmCulture(kingdom);

    private static bool Recent(double at, int years) => at >= 0d && Date.getYearsSince(at) < years;

    private static bool Monarchy(Kingdom kingdom) =>
        RegimeManager.IsMonarchy(kingdom.GetRegime()?.type) && !RepublicSystem.IsRepublic(kingdom.GetEmpire());

    // 二元帝国的国号："某某-某某"
    public static string DualName(Empire empire, string name)
    {
        long partner = empire?.data?.modern_empire?.partner ?? -1L;
        if (partner < 0) return name;
        Kingdom other = World.world?.kingdoms?.get(partner);
        return Alive(other) && other.GetEmpire() == empire ? string.Format(LM.Get("modern_empire_dual_name"), name, ModernEmpireRules.Stem(other.GetKingdomName())) : name;
    }

    // 剧本定下、手改过的国号眼下该不该改称"某某帝国"，或退位复位后改称王国(原来叫共和国的)；不用改的给空
    public static string CustomName(Empire empire)
    {
        if (KindOf(empire) != Kind.None || empire.CoreKingdom.GetOrCreate().west_dynastic && WesternTitles.Rank(empire.CoreKingdom) >= WesternTitles.RankEmperor)
            return RepublicSystem.IsRepublic(empire) ? null : ImperialName(empire);
        if (empire.data.modern_empire?.ended != true || !Monarchy(empire.CoreKingdom)) return null;
        string type = LM.Get(OverallHelperFunc.ResolveEmpireTypeKey(empire.CoreKingdom.GetRegime(), empire.CoreKingdom));
        return OverallHelperFunc.JoinNameParts(ModernEmpireRules.Stem(empire.CoreKingdom.GetCustomCountryName()), type);
    }

    // 去掉国体字样，改称"某某帝国"
    public static string ImperialName(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        string custom = core.GetCustomCountryName();
        string name = string.IsNullOrWhiteSpace(custom) ? empire.GetEmpireName() : core.GetOrCreate().custom_country_prefix + custom;
        return string.Format(LM.Get("restoration_empire_name"), DualName(empire, ModernEmpireRules.Stem(name)));
    }

    #region 胜负

    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || winner is not (WarWinner.Attackers or WarWinner.Defenders)) return;
        try
        {
            Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
            if (!Alive(attacker) || !Alive(defender)) return;
            Kingdom attackerTop = WesternRealm.TopOf(attacker), defenderTop = WesternRealm.TopOf(defender);
            // 自家人打自家人的不算
            if (attackerTop == defenderTop) return;
            bool attackersWon = winner == WarWinner.Attackers;
            float years = WarSituation.WarYears(war);
            Mark(war, attackersWon, true, years, attackersWon ? attackerTop : defenderTop, attackersWon ? defenderTop : attackerTop);
            Mark(war, !attackersWon, false, years, attackersWon ? defenderTop : attackerTop, null);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][近代帝国] 记胜负失败: {exception.Message}");
        }
    }

    // 大胜只归主战国；跟着打的盟国败了只看自己丢没丢城
    private static void Mark(War war, bool attackers, bool won, float years, Kingdom principal, Kingdom beaten)
    {
        List<Kingdom> side = (attackers ? war._list_attackers : war._list_defenders).Where(Alive).ToList();
        float losses = WarChronicle.Losses(war, attackers) / Math.Max(1f, side.Sum(CityPopulationSystem.KingdomBackground));
        double now = World.world.getCurWorldTime();
        foreach (Kingdom top in side.Select(WesternRealm.TopOf).Where(Alive).Distinct().ToList())
        {
            if (!RealmNamingSystem.IsWestern(top)) continue;
            KingdomExtension.KingdomExtraData data = top.GetOrCreate();
            if (won)
            {
                if (top == principal && CultureOf(top) != CultureOf(beaten) && Rules.MajorWar(years, losses)) data.foreign_victory_at = now;
                continue;
            }
            int lost = Math.Max(0, WarSituation.CitiesLost(war, top)), before = lost + WarSituation.SideCities(top);
            if (Rules.MajorDefeat(top == principal ? years : 0f, top == principal ? losses : 0f, before > 0 ? lost / (float)before : 0f)) data.major_defeat_at = now;
        }
    }

    #endregion

    #region 善后

    // 大败、失都的善后，每月查
    public static void Monthly()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (!Alive(empire)) continue;
            Kingdom core = empire.CoreKingdom;
            KingdomExtension.KingdomExtraData data = core.GetOrCreate();
            Kind kind = KindOf(empire);
            if (kind == Kind.None && !data.west_dynastic) continue;
            ModernEmpireState state = StateOf(empire);
            // 被革命改成共和、丢了帝号的：销掉记号
            if (RepublicSystem.IsRepublic(empire))
            {
                Close(empire, state);
                continue;
            }
            bool defeated = data.major_defeat_at > state.defeat_seen && data.major_defeat_at > state.since;
            if (defeated)
            {
                state.defeat_seen = data.major_defeat_at;
                state.defeats++;
            }
            if (kind == Kind.Plebiscite && (defeated || SeatLost(empire, state))) FallToOldHouse(empire, state);
            else if (kind == Kind.Federal && defeated) FallWithPrinces(empire, state);
            else if (kind == Kind.Dynastic || data.west_dynastic && StateModernization.IsModernPower(core)) Dynastic(empire, state, defeated);
        }
    }

    private static bool SeatLost(Empire empire, ModernEmpireState state)
    {
        City seat = state.seat_city < 0 ? null : World.world.cities.get(state.seat_city);
        return seat?.data != null && !seat.isRekt() && Alive(seat.kingdom) && WesternRealm.TopOf(seat.kingdom) != empire.CoreKingdom;
    }

    // 帝号到此为止：记下这一代的国号，等级落回王国(改了共和的下次称帝另算一代)
    private static void Close(Empire empire, ModernEmpireState state)
    {
        if (state.kind != 0)
        {
            state.ended = true;
            if (string.IsNullOrWhiteSpace(state.past_name)) state.past_name = ImperialName(empire);
        }
        state.kind = 0;
        state.partner = -1L;
        state.defeats = 0;
        empire.CoreKingdom.GetOrCreate().west_dynastic = false;
        WesternTitles.Uncrown(empire);
    }

    private static void FallToOldHouse(Empire empire, ModernEmpireState state)
    {
        string name = state.past_name = empire.GetEmpireFullName();
        double since = state.since;
        Kingdom core = empire.CoreKingdom;
        long reigning = empire.EmperorPerson.Identity?.specific_clan_id ?? -1L;
        Close(empire, state);
        // 旧王室还有能继承的就迎回
        Actor heir = state.old_house < 0 || state.old_house == reigning ? null : VirtualGenealogySystem.RealizeFirst(
            SpecificClanManager.Get(state.old_house)?.all_valid_members.Where(identity => !RealisticAgeSystem.Overdue(identity))
                .OrderByDescending(identity => identity.age), actor => !actor.isRekt() && actor.isAdult());
        bool restored = heir != null && empire.InstallHeadOfState(heir);
        if (restored)
            Tell(empire, string.Format(LM.Get("modern_empire_fall_restored"), name, heir.getName(), empire.GetEmpireFullName()));
        else if (!ToRepublic(empire))
            Tell(empire, string.Format(LM.Get("modern_empire_fall_kingdom"), name, empire.GetEmpireFullName()));
        WesternRealm.FreeSatellites(core, since, "modern_empire_satellites");
        LogService.LogInfo($"[EmpireCraft][近代帝国] {name} 退位，{(restored ? "旧王室复位" : RepublicSystem.IsRepublic(empire) ? "改共和" : "改称王国")}");
    }

    private static void FallWithPrinces(Empire empire, ModernEmpireState state)
    {
        string name = state.past_name = empire.GetEmpireFullName();
        List<Kingdom> princes = empire.kingdoms_list.Where(member => Alive(member) && member != empire.CoreKingdom && member.HasRulerPerson() && Monarchy(member)).ToList();
        string names = Names(princes);
        Close(empire, state);
        if (!ToRepublic(empire))
        {
            Tell(empire, string.Format(LM.Get("modern_empire_fall_kingdom"), name, empire.GetEmpireFullName()));
            return;
        }
        foreach (Kingdom prince in princes)
            if (Alive(prince) && prince.HasRulerPerson()) KingdomRulers.Vacate(prince);
        if (princes.Count > 0) Tell(empire, string.Format(LM.Get("modern_empire_princes"), name, names));
        LogService.LogInfo($"[EmpireCraft][近代帝国] {name} 战败改共和，{princes.Count} 邦君主退位");
    }

    // 改行共和：立国理念取国中信众最多的共和理念
    private static bool ToRepublic(Empire empire)
    {
        if (TechnologySystem.EraLockBlocksModern) return false;
        PartyIdeology ideology = IdeologyPopulationSystem.GetEmpireCounts(empire).Where(pair => ModernizationRules.Republican(pair.Key))
            .OrderByDescending(pair => pair.Value).Select(pair => pair.Key).DefaultIfEmpty(PartyIdeology.Centrism).First();
        return RepublicSystem.EstablishByLiberation(empire, ideology, "republic_imperial_defeat_history");
    }

    #endregion

    #region 王朝帝国

    private static List<Kingdom> Foreign(Empire empire) => empire.kingdoms_list.Where(member => Alive(member) && member != empire.CoreKingdom &&
        CultureOf(member) != CultureOf(empire.CoreKingdom)).OrderByDescending(member => member.cities?.Count ?? 0).ThenBy(member => member.id).ToList();

    private static void Dynastic(Empire empire, ModernEmpireState state, bool defeated)
    {
        long house = empire.EmperorPerson.Alive ? empire.EmperorPerson.Identity?.specific_clan_id ?? -1L : -1L;
        if (state.house < 0) state.house = house;
        List<Kingdom> foreign = Foreign(empire);
        Kingdom partner = foreign.FirstOrDefault(member => member.id == state.partner);
        if (partner == null) state.partner = -1L;
        // 皇室绝嗣，换了别家：各国不再奉同一位君主；手里没有异族之国的只是换了皇家
        if (foreign.Count == 0 && house >= 0) state.house = house;
        if (house >= 0 && state.house >= 0 && house != state.house)
        {
            Dissolve(empire, state, foreign);
            return;
        }
        if (defeated && foreign.Count > 0)
        {
            int cities = foreign[0].cities?.Count ?? 0;
            float unrest = cities == 0 ? 0f : foreign[0].cities.Count(CityStabilitySystem.Disaffected) / (float)cities;
            switch (Rules.AfterDefeat(state.defeats, partner != null, unrest))
            {
                case ModernEmpireRules.Outcome.Dissolve:
                    Dissolve(empire, state, foreign);
                    return;
                case ModernEmpireRules.Outcome.Dual:
                    partner = foreign[0];
                    MakeDual(empire, state, partner);
                    break;
            }
        }
        // 一君两府：皇帝兼做那一国的国王，那边不再离心
        if (partner == null || !empire.EmperorPerson.Alive) return;
        if (!KingdomRulers.IsRulerOf(empire.EmperorPerson, partner)) PersonalUnionService.CrownInUnion(partner, empire.EmperorPerson);
        partner.GetOrCreate().vassal_grudge = 0f;
    }

    private static void MakeDual(Empire empire, ModernEmpireState state, Kingdom partner)
    {
        string before = empire.GetEmpireFullName();
        state.kind = (int)Kind.Dynastic;
        if (state.since < 0d) state.since = World.world.getCurWorldTime();
        state.partner = partner.id;
        WesternTitles.Reassess(empire);
        Tell(empire, string.Format(LM.Get("modern_empire_dual"), before, partner.GetKingdomName(), empire.GetEmpireFullName()));
        LogService.LogInfo($"[EmpireCraft][近代帝国] {before} 二元化，另一国 {partner.GetKingdomName()}");
    }

    private static void Dissolve(Empire empire, ModernEmpireState state, List<Kingdom> foreign)
    {
        string name = empire.GetEmpireFullName();
        if (SecessionGate.Forbids("帝国瓦解", name)) return;
        state.past_name = name;
        Kingdom core = empire.CoreKingdom;
        PersonView emperor = empire.EmperorPerson;
        var free = new List<Kingdom>();
        foreach (Kingdom member in foreign)
        {
            if (emperor.Exists && KingdomRulers.IsRulerOf(emperor, member)) KingdomRulers.Vacate(member);
            empire.leave(member);
            if (Alive(member) && member.GetEmpire() != empire) free.Add(member);
        }
        // 直辖的异族之地连成片的由当地首领立国
        foreach (List<City> cluster in ForeignClusters(core, _ => true))
            if (AdministrativeControlSystem.ReleaseToLocal(core, cluster, _ => "restore", out _) is { } local) free.Add(local);
        state.house = -1L;
        Close(empire, state);
        ToRepublic(empire);
        Tell(empire, string.Format(LM.Get("modern_empire_dissolve"), name, free.Count == 0 ? LM.Get("label_none") : Names(free)));
        LogService.LogInfo($"[EmpireCraft][近代帝国] {name} 瓦解，{free.Count} 国独立");
    }

    // 本国手里别族的城，挨着的连成一片(都城除外)
    private static List<List<City>> ForeignClusters(Kingdom realm, Func<City, bool> fit)
    {
        string own = CultureOf(realm);
        var pool = new HashSet<City>(realm.cities.Where(city => city?.data != null && !city.isRekt() && city != realm.capital && fit(city) &&
                                                               CultureService.GetMainCulture(city) is { Length: > 0 } culture && culture != own));
        var clusters = new List<List<City>>();
        foreach (City seed in pool.OrderBy(city => city.id).ToList())
        {
            if (!pool.Remove(seed)) continue;
            var cluster = new List<City> { seed };
            for (int i = 0; i < cluster.Count; i++)
                foreach (City next in (IEnumerable<City>)cluster[i].neighbours_cities ?? Array.Empty<City>())
                    if (next != null && pool.Remove(next)) cluster.Add(next);
            clusters.Add(cluster);
        }
        return clusters;
    }

    #endregion

    #region 称帝

    public static void Yearly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom) || !RealmNamingSystem.IsWestern(kingdom)) continue;
            Empire empire = kingdom.GetEmpire();
            if (empire != null && empire.CoreKingdom != kingdom) continue;
            if (KindOf(empire) == Kind.Plebiscite)
            {
                CrownKin(empire);
                continue;
            }
            if (KindOf(empire) != Kind.None || !Recent(kingdom.GetOrCreate().foreign_victory_at, Rules.victory_fresh_years) ||
                WesternRealm.TopOf(kingdom) != kingdom || WarSituation.SideCities(kingdom) < Rules.imperial_cities || PuppetStateSystem.IsPuppet(kingdom) || !StateModernization.IsModernPower(kingdom)) continue;
            if (RepublicSystem.IsRepublic(empire)) TryPlebiscite(empire);
            else TryFederation(kingdom);
        }
    }

    // 记为近代帝国并当场定为帝国。同一国从前称过帝、中间断过的，另算一代
    private static void Crown(Empire empire, Kind kind, bool fromRepublic)
    {
        Kingdom core = empire.CoreKingdom;
        KingdomExtension.KingdomExtraData data = core.GetOrCreate();
        ModernEmpireState state = StateOf(empire);
        if (state.ended || fromRepublic && data.west_rank_known && data.west_rank >= WesternTitles.RankEmperor)
        {
            state.past_reigns++;
            if (string.IsNullOrWhiteSpace(state.past_name)) state.past_name = ImperialName(empire);
        }
        state.ended = false;
        state.kind = (int)kind;
        state.since = World.world.getCurWorldTime();
        state.seat_city = core.capital?.data?.id ?? -1L;
        state.defeats = 0;
        // 新立的帝制不被"本文化已废君主制"当年又改回共和，照常受废君压力、革命(见 RepublicSystem.TryModernizeLateMonarchy)
        data.scenario_monarchy = true;
        data.west_rank = WesternTitles.RankKing;
        data.west_rank_known = true;
        empire.data.empire_type_key = "";
        WesternTitles.Reassess(empire);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(core);
    }

    // 复辟帝制站稳了的(见 RestorationSystem.Succeed)也是这一种
    public static void OnRestored(Empire empire)
    {
        if (!Alive(empire) || !RealmNamingSystem.IsWestern(empire) || !Monarchy(empire.CoreKingdom)) return;
        StateOf(empire).old_house = empire.data.constitutional_economy?.deposed_royal_clan_id ?? -1L;
        Crown(empire, Kind.Plebiscite, true);
    }

    private static void TryPlebiscite(Empire empire)
    {
        ConstitutionalEconomyState economy = empire.data.constitutional_economy;
        ModernEmpireState state = StateOf(empire);
        if (RepublicSystem.IsTransitioning(empire) || economy.restoration_stage != 0 || RepublicSystem.IsOneParty(empire) ||
            RepublicSystem.FoundsOneParty(IdeologyFamilies.StateIdeology(empire)) || RepublicSystem.FoundsOneParty(economy.republic_ideology) ||
            Recent(state.vote_failed_at, Rules.caesar_cooldown_years) || UnityEngine.Random.value >= Rules.caesar_yearly) return;
        PersonView victor = CorpsSystem.Of(empire.CoreKingdom).Select(CorpsSystem.GeneralView)
            .Where(general => general.Alive && general.Adult && general.Identity != null && KingdomRulers.RealmOf(general) is var realm && (realm == null || realm == empire.CoreKingdom))
            .OrderByDescending(general => general.Renown).ThenBy(general => general.Identity.id).FirstOrDefault();
        // 革命后上台的元首声望压得过诸将的，他自己来
        PersonView head = empire.EmperorPerson;
        if (economy.republic_origin == 1 && head.Alive && (!victor.Exists || head.Renown >= victor.Renown)) victor = head;
        if (!victor.Exists) return;
        string name = victor.Name, before = empire.GetEmpireFullName();
        float vote = Rules.Vote(RestorationSystem.RepublicanShare(empire), victor.Renown);
        string percent = Math.Round(vote * 100f).ToString("0");
        if (!ModernEmpireRules.Carried(vote))
        {
            state.vote_failed_at = World.world.getCurWorldTime();
            Tell(empire, string.Format(LM.Get("modern_empire_vote_lost"), name, percent, before));
            return;
        }
        if (empire.EmperorPerson.Id != victor.Id && RepublicSystem.InstallHead(empire, victor) == null) return;
        // 从君主国改来的才有旧王室(剧本开局就是共和国的，记着的是头一位元首的家族)
        long house = economy.previous_regime >= 0 && RegimeManager.IsMonarchy((RegimeType)economy.previous_regime) ? economy.deposed_royal_clan_id : -1L;
        // 登基还只收实体：纯数据的这时落成，办完并回(同 RestorationSystem.Succeed)
        Actor body = KingdomRulerSummon.Take(empire, null, out bool fresh);
        if (body == null) return;
        economy.previous_regime = (int)RegimeType.Feudalism;
        RepublicSystem.RestoreByStrongman(empire, body);
        state.old_house = house;
        Crown(empire, Kind.Plebiscite, true);
        Tell(empire, string.Format(LM.Get("modern_empire_vote_won"), name, percent, before, empire.GetEmpireFullName()));
        KingdomRulerSummon.Release(body, fresh);
        LogService.LogInfo($"[EmpireCraft][近代帝国] {before} 公民投票 {percent}%，{name} 称帝，国号 {empire.GetEmpireFullName()}");
    }

    // 占来的异族之地：每年至多立一国，交给皇帝的亲族
    private static void CrownKin(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        double since = StateOf(empire).since;
        List<City> land = ForeignClusters(core, city => city.GetOrCreate().conquered_by == core.id && city.GetOrCreate().conquered_at >= since)
            .Where(cluster => cluster.Count >= Rules.kin_cities).OrderByDescending(cluster => cluster.Count).FirstOrDefault();
        if (land == null) return;
        long emperor = empire.EmperorPerson.Identity?.id ?? -1L;
        PersonView kin = (empire.EmperorPerson.Identity?._specificClan?.LivingPeople ?? new List<PersonalClanIdentity>())
            .Where(identity => identity.id != emperor && !core.IsHeir(identity)).Select(PersonView.Of)
            .Where(person => person.Alive && person.Adult && person.Male && KingdomRulers.RealmOf(person) == null)
            .OrderByDescending(person => person.Renown).ThenBy(person => person.Identity.id).FirstOrDefault();
        if (!kin.Exists) return;
        string name = kin.Name;
        Kingdom realm = AdministrativeControlSystem.ReleaseToLocal(core, land, local =>
        {
            FeudalVassalService.ForceBind(core, local);
            return "kin";
        }, out _, kin);
        if (realm == null) return;
        Tell(empire, string.Format(LM.Get("modern_empire_kin"), empire.GetEmpireFullName(), realm.GetKingdomName(), name));
        LogService.LogInfo($"[EmpireCraft][近代帝国] {empire.GetEmpireFullName()} 立亲族 {name} 为 {realm.GetKingdomName()} 之王，{land.Count} 城");
    }

    private static void TryFederation(Kingdom leader)
    {
        Empire empire = leader.GetEmpire();
        if (leader.GetRegime()?.type != RegimeType.Feudalism || !Monarchy(leader) || !leader.HasRulerPerson() ||
            empire != null && !WesternTitles.StyledAsKingdom(empire) || !TechnologySystem.RealmHasTech(leader, "nationalism") ||
            UnityEngine.Random.value >= Rules.federal_yearly) return;
        string culture = CultureOf(leader);
        double power = leader.GetNationalPower();
        List<Kingdom> kin = World.world.kingdoms.list.Where(other => Alive(other) && other != leader && WesternRealm.TopOf(other) == other &&
            CultureOf(other) == culture && Monarchy(other)).ToList();
        if (kin.Any(other => other.GetNationalPower() > power)) return;
        var willing = new HashSet<Kingdom>(kin.Where(other => other.HasRulerPerson() && !PuppetStateSystem.IsPuppet(other) && !leader.isEnemy(other) &&
            !(other.IsEmpire() && WesternTitles.Rank(other) >= WesternTitles.RankEmperor) && Rules.Accepts(other.GetNationalPower(), power)));
        // 只收与盟主连成片的
        var states = new List<Kingdom>();
        var reach = new Queue<Kingdom>();
        reach.Enqueue(leader);
        while (reach.Count > 0)
            foreach (Kingdom next in Neighbours(reach.Dequeue()))
                if (willing.Remove(next))
                {
                    states.Add(next);
                    reach.Enqueue(next);
                }
        if (states.Count < Rules.federal_states) return;
        string names = Names(states), before = empire?.GetEmpireFullName() ?? leader.GetKingdomName();
        empire ??= ModClass.EMPIRE_MANAGER.NewEmpire(leader, allowCultureRival: true);
        if (empire?.data == null) return;
        int joined = 0;
        foreach (Kingdom state in states)
        {
            List<Kingdom> members = state.IsEmpire() ? state.GetEmpire().kingdoms_list.Where(Alive).ToList() : new List<Kingdom>();
            if (!members.Contains(state)) members.Insert(0, state);
            if (state.IsEmpire()) ModClass.EMPIRE_MANAGER.dissolveEmpire(state.GetEmpire());
            foreach (Kingdom member in members)
            {
                if (!Alive(member)) continue;
                empire.join(member, pForce: true, pLegitimacyTransfer: true);
                if (member.GetEmpire() == empire) joined++;
            }
        }
        if (joined == 0) return;
        Crown(empire, Kind.Federal, false);
        Tell(empire, string.Format(LM.Get("modern_empire_federal"), before, names, empire.EmperorPerson.Name, empire.GetEmpireFullName()));
        LogService.LogInfo($"[EmpireCraft][近代帝国] {before} 受 {states.Count} 邦推举称帝，国号 {empire.GetEmpireFullName()}");
    }

    private static IEnumerable<Kingdom> Neighbours(Kingdom realm)
    {
        IEnumerable<Kingdom> lands = realm.GetEmpire()?.CoreKingdom == realm ? realm.GetEmpire().kingdoms_list.Where(Alive) : new[] { realm };
        return lands.SelectMany(land => land.cities).Where(city => city?.neighbours_kingdoms != null).SelectMany(city => city.neighbours_kingdoms)
            .Where(Alive).Select(WesternRealm.TopOf).Where(other => other != null && other != realm).Distinct().ToList();
    }

    #endregion

    private static string Names(IEnumerable<Kingdom> realms) => string.Join(LM.Get("list_separator"), realms.Select(realm => realm.GetKingdomName()));

    private static void Tell(Empire empire, string text)
    {
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        empire.RecordHistory(directContent: text, kingdomId: empire.CoreKingdom.id);
    }
}
