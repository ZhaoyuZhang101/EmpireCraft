using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 流亡政府(用户 2026-11-10 "流亡政府机制")：近代国家亡于外敌时不就此灭亡，元首带着政府流亡到盟国或同仇敌忾的国家，
// 等盟军打回来再还都。史例：大韩民国临时政府(上海→重庆)、海尔·塞拉西流亡英国、二战中波兰、荷兰、挪威、比利时、
// 希腊、南斯拉夫的政府流亡伦敦，菲律宾自治邦政府流亡华盛顿。
//   · 什么时候流亡：近代国家(现代政体、君主立宪，或科技进了电气时代，见 ExileRules.ModernEnough)在战争里丢掉最后一座城，
//     又找得到东道国(与占领者交战的、盟国、交情很好的，见 ExileRules.HostScore)；子天下的藩属不论近代与否都投奔宗主(见 SubTianxia)。城易手之前(CityPatch.joinAnotherKingdom 的前置)
//     把元首、储君与要员带出城：原版城易手时城里的人全归新主，不先带出来元首就成了占领者的人；
//   · 流亡期间：没有城、没有兵，随员是无城之人(仍算本国的人，原版不把文明国家的人并进别的城；无小人模式的流民收拢也跳过无城之国)，
//     住在东道国都城外；外交关系、战争状态照旧；
//   · 待收复的旧城：最后丢的那座城，连同流亡时被占领者占着的本国法理之城(剧本开局流亡的，是认领地区里的城)；
//   · 还都：这些旧城落到东道国、盟国或正与占领者交战的国家手里(ExileRules.Liberator)，就交还给流亡政府；第一座交还的城作都城，
//     政府还都、随员入城；还都后 LiberationYears 年内盟军打回的旧城照样交还；
//   · 东道国亡了、与流亡政府交战、站到占领者一边：另投别国，找不到就解散(随员入籍东道国)；流亡满 ExpireYears 年还没还都也解散。
// 剧本可开局即流亡(大韩民国临时政府寄居中华民国，见 WorldMapPolity.exile 与 WorldMapScenario.BuildExiles)。
public static class ExileGovernmentSystem
{
    // 自己往回交城时不再触发流亡判定
    private static bool _restoring;

    public static bool IsExiled(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && kingdom.GetOrCreate().exile_since >= 0d;

    public static Kingdom Host(Kingdom exile)
    {
        if (exile?.data == null) return null;
        long id = exile.GetOrCreate().exile_host_id;
        Kingdom host = id < 0 ? null : World.world?.kingdoms?.get(id);
        return host?.data == null || host.isRekt() ? null : host;
    }

    private static Kingdom Enemy(Kingdom exile)
    {
        long id = exile?.data == null ? -1L : exile.GetOrCreate().exile_enemy_id;
        Kingdom enemy = id < 0 ? null : World.world?.kingdoms?.get(id);
        return enemy?.data == null || enemy.isRekt() ? null : enemy;
    }

    #region 关系判定

    // 一国所在的一方：帝国按中央；殖民地按宗主；傀儡按主国
    private static Kingdom Realm(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        Kingdom root = PuppetStateSystem.Master(kingdom) ?? ColonySystem.MetropoleOf(kingdom) ?? kingdom;
        Empire empire = root.GetEmpire();
        return empire?.CoreKingdom != null && !empire.isRekt() ? empire.CoreKingdom : root;
    }

    private static bool AtWar(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a == b) return false;
        if (a.isInWarWith(b)) return true;
        Kingdom ra = Realm(a), rb = Realm(b);
        return ra != null && rb != null && ra != rb && ra.isInWarWith(rb);
    }

    private static bool Allied(Kingdom a, Kingdom b) =>
        a?.data != null && b?.data != null && a.hasAlliance() && b.hasAlliance() && a.getAlliance() == b.getAlliance();

    // 站在占领者一边：占领者本身、同一帝国、殖民地、傀儡、同盟
    private static bool SidesWith(Kingdom kingdom, Kingdom enemy)
    {
        if (kingdom?.data == null || enemy?.data == null) return false;
        if (kingdom == enemy || Realm(kingdom) == Realm(enemy)) return true;
        return Allied(kingdom, enemy) || Allied(Realm(kingdom), Realm(enemy));
    }

    private static int Opinion(Kingdom a, Kingdom b) => World.world?.diplomacy?.getOpinion(a, b)?.total ?? 0;

    private static int HostScore(Kingdom candidate, Kingdom exile, Kingdom enemy) =>
        ExileRules.HostScore(enemy != null && AtWar(candidate, enemy), Allied(candidate, exile), Opinion(candidate, exile),
            AtWar(candidate, exile), enemy != null && SidesWith(candidate, enemy));

    private static bool CanHost(Kingdom candidate, Kingdom exile)
    {
        if (candidate?.data == null || candidate.isRekt() || candidate.wild || !candidate.isCiv() || candidate == exile) return false;
        if (candidate.capital == null || candidate.capital.isRekt() || (candidate.cities?.Count ?? 0) == 0) return false;
        // 东道国得自己做主：帝国中央或独立国；流亡政府、傀儡、殖民地不收留
        if (candidate.IsInEmpire() && !candidate.IsEmpire()) return false;
        return !IsExiled(candidate) && !PuppetStateSystem.IsPuppet(candidate) && !ColonySystem.IsColony(candidate);
    }

    // 子天下藩属的宗主收留它(宗主自己没站到占领者一边、没与它交战)
    private static Kingdom Shelter(Kingdom exile, Kingdom enemy)
    {
        Kingdom lord = SubTianxia.Suzerain(exile);
        return lord != null && CanHost(lord, exile) && !AtWar(lord, exile) && (enemy == null || !SidesWith(lord, enemy)) ? lord : null;
    }

    internal static Kingdom PickHost(Kingdom exile, Kingdom enemy, Kingdom except = null)
    {
        Kingdom best = null;
        int bestScore = int.MinValue;
        double bestPower = -1d;
        foreach (Kingdom candidate in World.world.kingdoms.list)
        {
            if (candidate == except || !CanHost(candidate, exile)) continue;
            int score = HostScore(candidate, exile, enemy);
            if (!ExileRules.AcceptableHost(score)) continue;
            double power = candidate.GetNationalPower();
            if (score < bestScore || score == bestScore && power <= bestPower) continue;
            best = candidate;
            bestScore = score;
            bestPower = power;
        }
        return best;
    }

    #endregion

    #region 流亡


    // CityPatch.joinAnotherKingdom 的前置里、城真正易手之前调：这座城一走，本国就一座城都没有了
    public static void BeforeCityLeaves(City city, Kingdom loser, Kingdom taker, bool captured)
    {
        if (_restoring || city?.data == null || loser?.data == null || taker?.data == null || loser == taker) return;
        try
        {
            if (loser.wild || !loser.isCiv() || loser.cities == null || loser.cities.Count != 1 || loser.cities[0] != city) return;
            if (IsExiled(loser) || PuppetStateSystem.IsPuppet(loser) || ColonySystem.IsColony(loser) || !loser.HasRulerPerson()) return;
            // 战争里丢的：攻占，或与接手的一方正在交战
            if (!captured && !AtWar(loser, taker)) return;
            // 帝国的成员、行政区不流亡(城归了谁是帝国里的事)；帝国中央连同成员一座城都不剩才算
            if (loser.IsInEmpire() && !loser.IsEmpire()) return;
            Empire empire = loser.GetEmpire();
            if (empire?.kingdoms_list != null && empire.kingdoms_list.Any(member => member != null && member != loser && !member.isRekt() &&
                                                                                    (member.cities?.Count ?? 0) > 0)) return;
            // 造反的、流寇不流亡
            if (loser.IsFactionRebelling() || loser.IsLocalRebelling() || WorldMap.ScenarioEventSystem.Roving(loser)) return;
            Kingdom enemy = Realm(taker);
            // 子天下的藩属亡于外敌(见 SubTianxia)：不论近代与否，君臣投奔宗主，宗主打回旧城就交还复国
            Kingdom shelter = Shelter(loser, enemy);
            if (shelter == null && !StateModernization.IsModernPower(loser)) return;
            Kingdom host = shelter ?? PickHost(loser, enemy);
            if (host == null) return;
            var lost = new List<City> { city };
            // 待收复：流亡时被占领者一边占着的本国法理之城
            HashSet<long> titles = new HashSet<long>((loser.GetControlledTitle() ?? new List<KingdomTitle>())
                .Concat(new[] { loser.GetMainTitle(), city.GetTitle() }).Where(title => title?.data != null).Select(title => title.data.id));
            foreach (City other in World.world.cities.list)
            {
                if (other?.data == null || other.isRekt() || other == city || other.kingdom == null) continue;
                KingdomTitle title = other.GetTitle();
                if (title?.data != null && titles.Contains(title.data.id) && SidesWith(other.kingdom, enemy)) lost.Add(other);
            }
            Begin(loser, host, enemy, lost.Select(entry => entry.data.id), city);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][流亡政府] {loser?.data?.name} 流亡失败: {exception.Message}");
        }
    }

    // 开始流亡：记下东道国、占领者、待收复的旧城，随员出城去东道国都城。leaving 是正在丢的城(剧本开局流亡的为空，quiet 不记史书)
    public static void Begin(Kingdom exile, Kingdom host, Kingdom enemy, IEnumerable<long> claims, City leaving, bool quiet = false)
    {
        KingdomExtension.KingdomExtraData data = exile.GetOrCreate();
        data.exile_host_id = host.data.id;
        data.exile_since = World.world.getCurWorldTime();
        data.exile_enemy_id = enemy?.data?.id ?? -1L;
        data.exile_returned_at = -1d;
        data.exile_city_ids = (data.exile_city_ids ?? new List<long>()).Concat(claims ?? Enumerable.Empty<long>()).Distinct().ToList();
        Evacuate(exile, leaving, host);
        if (quiet) return;
        string text = string.Format(LM.Get("exile_begin_history"), exile.GetKingdomName(), host.GetKingdomName(),
            host.capital?.GetCityName() ?? host.GetKingdomName());
        EventRecorder.Record(exile, text);
        TranslateHelper.LogEventMessage(text, host);
        LogService.LogInfo($"[EmpireCraft][流亡政府] {exile.GetKingdomName()} 流亡 {host.GetKingdomName()}，待收复 {data.exile_city_ids.Count} 城");
    }

    // 随员：元首、储君、元首的家人，再按声望取本国的要人(官员、名将名臣……)，至多 MaxEntourage 人
    private static List<Actor> Entourage(Kingdom exile)
    {
        Actor king = exile.RulerBody(), heir = exile.GetHeir();
        return exile.units.ToList()
            .Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.asset?.civ == true && !actor.asset.is_boat &&
                            actor.kingdom == exile)
            .Select(actor => (actor, rank: actor == king ? 0 : actor == heir ? 1 :
                king?.clan != null && actor.clan == king.clan ? 2 : actor == king?.lover ? 2 :
                CityPopulationSystem.IsCourtFigure(actor) ? 3 : 9))
            .Where(entry => entry.rank < 9)
            .OrderBy(entry => entry.rank).ThenByDescending(entry => entry.actor.renown)
            .Take(ExileRules.MaxEntourage).Select(entry => entry.actor).ToList();
    }

    // 随员出城：地图上的人编进流亡政府。没有实体的储君、元首子女兄弟按人认、不落成(2026-12-01 第 5 期)——
    // 族谱照记在沦陷的旧城，元首死了按族谱接班，接班的那一位才落成复核(见 Succeed)；
    // 以前流亡时就把储君与至多 4 名成年近亲落成带走
    private static void Evacuate(Kingdom exile, City leaving, Kingdom host)
    {
        WorldTile at = host?.capital?.getTile();
        foreach (Actor actor in Entourage(exile))
        {
            try
            {
                // 离城不离国：无城之人仍算本国的人(原版 joinCity(null) 不改国家)
                if (actor.city != null) actor.joinCity(null);
                if (at != null) actor.setCurrentTilePosition(at);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][流亡政府] {actor.getName()} 随行失败: {exception.Message}");
            }
        }
    }

    // 编进流亡政府：离开所在的城(城已不属本国)、归本国，住到东道国都城外(接班时才落成的储君、宗亲，
    // 别的途径即位、落成在沦陷旧城里的元首)
    private static void Join(Kingdom exile, Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive()) return;
        try
        {
            if (actor.city != null) actor.joinCity(null);
            if (actor.kingdom != exile) actor.setKingdom(exile);
            WorldTile at = Host(exile)?.capital?.getTile();
            if (at != null) actor.setCurrentTilePosition(at);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][流亡政府] {actor.getName()} 随行失败: {exception.Message}");
        }
    }

    // 没有实体的人算不算跟着流亡政府：族谱记的城在本国，或是待收复的旧城(流亡时留在沦陷的城里)
    private static bool Follows(Kingdom exile, PersonView person)
    {
        if (!person.Virtual) return false;
        if (person.Kingdom == exile) return true;
        City city = person.City;
        List<long> claims = exile.GetOrCreate().exile_city_ids;
        return city?.data != null && claims != null && claims.Contains(city.data.id);
    }

    // 先君留下的没有实体的成年近亲(子女、兄弟)，跟着流亡政府的(见 Follows)
    private static IEnumerable<PersonView> VirtualKin(Kingdom exile, PersonalClanIdentity ruler) =>
        ruler == null ? Enumerable.Empty<PersonView>()
            : KinRoster.Children(ruler).Concat(KinRoster.Siblings(ruler))
                .Where(person => KinRoster.Available(person) && person.age >= KinRoster.AdultAge && !person.is_concubine)
                .GroupBy(person => person.id).Select(group => PersonView.Of(group.First()))
                .Where(person => Follows(exile, person));

    #endregion

    #region 每月

    private static object _world;
    private static double _lastMonth = -1d;

    public static void ResetWorldState()
    {
        _world = null;
        _lastMonth = -1d;
    }

    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, world))
        {
            _world = world;
            _lastMonth = -1d;
        }
        double now = world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        _lastMonth = now;
        foreach (Kingdom kingdom in world.kingdoms.list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            try
            {
                if (data.exile_since >= 0d) Upkeep(kingdom, data);
                else if (data.exile_returned_at >= 0d)
                {
                    // 还都后的收复期：盟军打回来的旧城照样交还；期满不再记
                    if (ExileRules.InLiberationWindow(Date.getYearsSince(data.exile_returned_at))) Liberate(kingdom, data);
                    else
                    {
                        data.exile_returned_at = -1d;
                        data.exile_city_ids = null;
                    }
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][流亡政府] {kingdom.data.name} 月结失败: {exception.Message}");
            }
        }
    }

    private static void Upkeep(Kingdom exile, KingdomExtension.KingdomExtraData data)
    {
        // 别的途径拿回了城(剧情献城、自己打回来)：就此还都
        if ((exile.cities?.Count ?? 0) > 0)
        {
            Return(exile, data, exile.capital ?? exile.cities[0]);
            return;
        }
        // 元首按人认(纯数据君主原版 king 是空的，见 KingdomRulers)，不然每月都当成没了元首
        if (!exile.HasRulerPerson() && !Succeed(exile))
        {
            Dissolve(exile, data, "exile_dissolved_leaderless_history");
            return;
        }
        // 元首随流亡政府住在东道国都城外：别的途径即位、落成在沦陷旧城里的(储君按人认，即位才落成)这时接过来；
        // 兼领别国的(共主)不动
        Actor king = exile.RulerBody();
        if (king?.data != null && !king.isRekt() && king.isAlive() && (king.city != null || king.kingdom != exile) &&
            !(KingdomRulers.RealmOf(king) is Kingdom home && home != exile))
            Join(exile, king);
        if (ExileRules.Expired(Date.getYearsSince(data.exile_since)))
        {
            Dissolve(exile, data, "exile_dissolved_expired_history");
            return;
        }
        Kingdom host = Host(exile), enemy = Enemy(exile);
        if (!CanHost(host, exile) || ExileRules.HostScore(false, false, 0, AtWar(host, exile), enemy != null && SidesWith(host, enemy)) == int.MinValue)
        {
            Kingdom next = PickHost(exile, enemy, host);
            if (next == null)
            {
                Dissolve(exile, data, "exile_dissolved_homeless_history");
                return;
            }
            data.exile_host_id = next.data.id;
            Evacuate(exile, null, next);
            string text = string.Format(LM.Get("exile_move_history"), exile.GetKingdomName(), next.GetKingdomName(),
                next.capital?.GetCityName() ?? next.GetKingdomName());
            EventRecorder.Record(exile, text);
            TranslateHelper.LogEventOnly(text, next);
        }
        Liberate(exile, data);
    }

    // 元首死了：储君、年长的要人接任。储君、宗亲按族谱也能接班(2026-12-01 第 5 期)：流亡时不再把没有实体的储君、近亲
    // 落成带走，接班时才落成复核那一位，不合格的当场并回人口、换下一位
    private const int SucceedRealizeTries = 3;

    private static bool Succeed(Kingdom exile)
    {
        PersonalClanIdentity last = SpecificClanManager.getPerson(exile.GetOrCreate().last_ruler_identity_id);
        SpecificClan royal = last?._specificClan;
        Actor next = null;
        bool fresh = false;
        long skipIdentity = -1L;
        // 储君：随流亡政府在地图上的照旧；没有实体、留在本国或沦陷旧城的，这时落成复核(不合格的储位另立，见 HeirBody)
        PersonView heir = exile.GetHeirPerson();
        if (heir.Body != null)
        {
            if (heir.Body.isAlive() && heir.Body.kingdom == exile && heir.Body.isAdult()) next = heir.Body;
        }
        else if (heir.Adult && Follows(exile, heir))
        {
            next = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirBody(exile);
            fresh = next != null;
            if (next != null && !next.isAdult())
            {
                // 族谱算成年、落成后照原版还不算成年的：不接班，并回人口(储位照旧，见 GetHeirPerson)
                VirtualGenealogySystem.Unrealize(next);
                next = null;
                fresh = false;
            }
            // 储君这一步没成：下面的宗亲名单里不再落成他一次
            if (next == null) skipIdentity = heir.Identity?.id ?? -1L;
        }
        if (next == null)
        {
            // 随员(地图上的无城之人)与留在旧城的宗亲(没有实体的子女、兄弟)：宗室在先(以前只按声望，元首一死常由外人接任)，再按声望
            SpecificClan ClanOf(PersonView person) => person.Body != null ? person.Body.GetSpecificClan() : person.Identity?._specificClan;
            IEnumerable<PersonView> pool = exile.units
                .Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                actor.asset?.civ == true && !actor.asset.is_boat && actor.kingdom == exile)
                .Select(PersonView.Of).Concat(VirtualKin(exile, last).Where(person => person.Identity?.id != skipIdentity))
                .OrderByDescending(person => royal != null && SpecificClanManager.SameLineage(ClanOf(person), royal))
                .ThenByDescending(person => person.Renown);
            int tries = 0;
            foreach (PersonView person in pool)
            {
                if (person.Body != null)
                {
                    next = person.Body;
                    break;
                }
                if (tries++ >= SucceedRealizeTries) continue;
                next = PersonRef.Take(person.Identity, actor => actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson(), out fresh);
                if (next != null) break;
            }
        }
        if (next == null) return false;
        if (!KingdomRulers.Appoint(exile, next))
        {
            // 没即位成：为接班刚落成的当场并回人口(还在所在的城里，先即位后才接进流亡政府)
            PersonRef.Release(next, fresh);
            return false;
        }
        if (next.city != null || next.kingdom != exile) Join(exile, next);
        return true;
    }

    // 待收复的旧城落在东道国、盟国、与占领者交战的国家手里：交还
    private static void Liberate(Kingdom exile, KingdomExtension.KingdomExtraData data)
    {
        if (data.exile_city_ids == null || data.exile_city_ids.Count == 0) return;
        Kingdom host = Host(exile), enemy = Enemy(exile);
        var returned = new List<City>();
        foreach (long id in data.exile_city_ids.ToList())
        {
            City city = World.world.cities.get(id);
            if (city?.data == null || city.isRekt()) continue;
            Kingdom holder = city.kingdom;
            if (holder == null || holder == exile || holder.wild) continue;
            bool liberator = ExileRules.Liberator(holder == host || Realm(holder) == host, Allied(holder, exile),
                enemy != null && AtWar(holder, enemy), enemy != null && SidesWith(holder, enemy), AtWar(holder, exile));
            if (!liberator) continue;
            // 不夺人家的都城
            if (holder.capital == city && (holder.cities?.Count ?? 0) > 1) continue;
            returned.Add(city);
        }
        if (returned.Count == 0) return;
        _restoring = true;
        try
        {
            foreach (City city in returned)
            {
                Kingdom from = city.kingdom;
                city.joinAnotherKingdom(exile);
                if (city.kingdom == exile)
                    LogService.LogInfo($"[EmpireCraft][流亡政府] {from?.GetKingdomName()} 把 {city.GetCityName()} 交还 {exile.GetKingdomName()}");
            }
        }
        finally
        {
            _restoring = false;
        }
        City seat = returned.FirstOrDefault(city => city.kingdom == exile);
        if (seat != null && IsExiled(exile)) Return(exile, data, seat);
    }

    // 还都：第一座交还的城作都城，随员入城
    private static void Return(Kingdom exile, KingdomExtension.KingdomExtraData data, City seat)
    {
        data.exile_since = -1d;
        data.exile_host_id = -1L;
        data.exile_returned_at = World.world.getCurWorldTime();
        if (seat != null && seat.kingdom == exile)
        {
            exile.setCapital(seat);
            foreach (Actor actor in exile.units.ToList())
                if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.city == null && actor.kingdom == exile &&
                    actor.asset?.civ == true && !actor.asset.is_boat)
                    actor.joinCity(seat);
            // 没有实体的元首、储君(纯净地图)：族谱记的城还是沦陷前的旧城，改到新都(人物视图的国跟着所在城走)
            SettleData(exile, seat);
        }
        string text = string.Format(LM.Get("exile_return_history"), exile.GetKingdomName(), seat?.GetCityName() ?? "");
        EventRecorder.Record(exile, text);
        TranslateHelper.LogEventMessage(text, exile);
    }

    // 解散：随员入籍东道国(进东道国都城)，本国随之无人而亡
    private static void Dissolve(Kingdom exile, KingdomExtension.KingdomExtraData data, string historyKey)
    {
        Kingdom host = Host(exile);
        string text = string.Format(LM.Get(historyKey), exile.GetKingdomName(), host?.GetKingdomName() ?? "");
        EventRecorder.Record(exile, text);
        TranslateHelper.LogEventOnly(text, exile);
        data.exile_since = -1d;
        data.exile_host_id = -1L;
        data.exile_city_ids = null;
        City refuge = host?.capital;
        if (refuge == null || refuge.isRekt()) return;
        foreach (Actor actor in exile.units.ToList())
            if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.city == null && actor.asset?.civ == true && !actor.asset.is_boat)
                actor.joinCity(refuge);
        // 没有实体的元首、储君一并入籍东道国
        SettleData(exile, refuge);
    }

    // 没有实体的元首、储君(纯净地图下多是纯数据人，没有可以入城的实体)：族谱记的城改到 city。兼领别国的元首(共主)不动
    private static void SettleData(Kingdom exile, City city)
    {
        if (city?.data == null || city.isRekt()) return;
        PersonView ruler = exile.RulerPerson();
        if (ruler.Virtual && !(KingdomRulers.RealmOf(ruler) is Kingdom home && home != exile)) ruler.MoveTo(city);
        PersonView heir = exile.GetHeirPerson();
        if (heir.Virtual) heir.MoveTo(city);
    }

    #endregion
}
