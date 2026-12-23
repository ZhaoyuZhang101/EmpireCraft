using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 两种人口模式共用年度维护。每帧至多审一国、一次审完(见 RealmPieces)，跨封国的帝国陆路也算连通。
// 被围的飞地归围它的国(用户 2026-12-21 截图越境内嵌着辽的城："战争结束后被包围的飞地直接打包送给包围他的国家不就好了")：
//   · 四邻的陆地有 ProvinceRules.enclosed_share 以上是同一家(帝国连同各成员、从属国)的、又不靠外海的一片，连城带成员国整片划给它，
//     帝国的照战后分配分给各行政区；夹在几国之间的、靠海的照旧自立(下面)。两边还在打仗的不划，断了补给由战线管(见 FrontSystem.CutOff)；
// 飞地独立(用户 2026-10-27 截图西辽汗国"飞地维护 202 区域"："都说了飞地要独立""这个西遼汗国的地盘隔这么远")：
//   · 与都城同在一块陆地、却被别国隔开的陆上飞地，每年结算时整片自立——整个在这片里的成员国连国离开帝国，
//     本国的无人区(挂在本国法理上的，见 WildernessSystem.OwnerOf；用户 2026-10-29 "取得这个法理的国家就把这些无人区算作本国范围")
//     算本国的地，只隔着它的两片连着、不算飞地(它只用来连通，不算进哪一片、不收维护费)；
//     其余的城按原属国各自由当地首领立国(都城、正在打仗、被占领、神力拉入保护期内的那片今年不动)；
//   · 隔海的照旧交维护费，连年财政吃紧时也是整片自立，不再交给接壤的邻国(以前"交接给接壤的某国")；
//   · 不开财政也照样审计、照样让陆上飞地自立，只是不收维护费；
//   · 正统崩坏(帝国正统不到 FalterLegitimacy，同日用户截图神圣瑞典帝国正统 0、苛政满额，"明摆着已经没法控制这么多国家，
//     领土已经缩回法理地了，维持飞地以及这些地方国王服从他也没任何好处，为什么他不主动放弃自己的海外领土，以及其他国王为什么不独立"
//     "不这么做这个地块真的很乱")：隔海的领土也整片放弃(自立)，都城在本帝国法理之外、或远在中央控制范围之外的成员国一律自立。
public static class ExclaveMaintenanceSystem
{
    private const int FalterLegitimacy = 30;
    private sealed class Audit
    {
        public Kingdom realm;
        public City capital;
        public List<List<TileZone>> components;
    }

    private static readonly Queue<long> Pending = new();
    private static readonly HashSet<long> Queued = new();
    private static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    // 本国(连同本帝国成员)法理上的无人区
    private static bool OwnWild(TileZone zone, Kingdom realm) =>
        WildernessSystem.IsWild(zone) && WildernessSystem.OwnerOf(zone) is Kingdom owner && Realm(owner) == realm;

    private static bool Valid(City city, Kingdom realm) => city?.data != null && !city.isRekt() &&
        !AncientWarfareCompatibility.OwnsObject(city) && Realm(city.kingdom) == realm;

    public static void ResetWorldState() { Queued.Clear(); Pending.Clear(); }

    public static void ModeChanged()
    {
        ResetWorldState();
        // 人口统计来源变化不等于新财政年度，保留已付维护费和压力记录。
    }

    public static string Status(Kingdom kingdom)
    {
        var state = kingdom == Realm(kingdom) ? kingdom?.GetOrCreate().exclave_maintenance : null;
        if (state == null || state.last_settled < 0d) return null;
        string text = string.Format(LM.Get("exclave_maintenance_format"), state.zones, MoneyDisplay.Format(state.annual_cost));
        if (state.unpaid > 0) text += " · " + string.Format(LM.Get("exclave_unpaid_format"), MoneyDisplay.Format(state.unpaid));
        return text;
    }

    public static void Check(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() ||
            AncientWarfareCompatibility.Owns(kingdom) || Realm(kingdom) != kingdom || ColonySystem.IsColony(kingdom) ||
            !Valid(kingdom.capital, kingdom) || Queued.Contains(kingdom.id)) return;
        ExclaveMaintenanceData state = kingdom.GetOrCreate().exclave_maintenance;
        double now = World.world.getCurWorldTime();
        if (state?.last_settled >= 0d && now >= state.last_settled && Date.getYearsSince(state.last_settled) < 1)
            return;
        Queued.Add(kingdom.id);
        Pending.Enqueue(kingdom.id);
    }

    public static void Tick()
    {
        if (World.world == null || ModClass.IS_CLEAR) { ResetWorldState(); return; }
        if (!SimulationFrameBudget.HasTime || Pending.Count == 0) return;
        long id = Pending.Dequeue();
        Queued.Remove(id);
        try { Run(World.world.kingdoms.get(id)); }
        catch (Exception error) { LogService.LogWarning($"[EmpireCraft] 飞地审计失败({id}): {error.Message}"); }
    }

    private static void Run(Kingdom realm)
    {
        // 连不上的小片先归接壤的一家，剩下的(隔海的、大片的)再照下面的规矩
        RealmContinuity.Settle(realm);
        // 奉义帝的各国不是朝廷的飞地(见 RighteousEmperor)
        if (realm?.data == null || realm.isRekt() || RighteousEmperor.Active(realm.GetEmpire()) || Realm(realm) != realm || !Valid(realm.capital, realm)) return;
        Finish(new Audit
        {
            realm = realm, capital = realm.capital,
            components = RealmPieces.Split(StateSettlementSystem.ExpansionCities(realm).Where(city => Valid(city, realm)).Distinct(), zone => OwnWild(zone, realm))
        });
    }

    private static void Finish(Audit work)
    {
        List<TileZone> home = work.components.FirstOrDefault(part => part.Contains(work.capital.getTile()?.zone));
        if (home == null) return;
        var remote = work.components.Where(part => part != home).ToList();
        // 陆上飞地整片自立；正统崩坏的帝国隔海的也放弃(见文件头)
        WorldTile seat = work.capital.getTile();
        Layer.Empire empire = work.realm.IsEmpire() ? work.realm.GetEmpire() : null;
        // 够格采用当地制度的(入主中原正筹备)：异族之地那笔扣分采用了就消，不算崩坏(见 CompositeEmpireService.GetAdoptionStatus)
        bool faltering = empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.Legitimacy < FalterLegitimacy &&
                         !CompositeEmpireService.GetAdoptionStatus(empire).IsEligible;
        foreach (List<TileZone> part in remote.ToList())
            if (HandOver(work, part) || (faltering || seat != null && part.FirstOrDefault()?.centerTile is WorldTile at && at.isSameIsland(seat)) &&
                Secede(work, part)) remote.Remove(part);
        if (faltering) ReleaseDistantMembers(empire, work.realm);
        var state0 = work.realm.GetOrCreate().exclave_maintenance ??= new ExclaveMaintenanceData();
        if (!TreasurySystem.Enabled(work.realm))
        {
            state0.last_settled = World.world.getCurWorldTime();
            state0.zones = remote.Sum(part => part.Count);
            return;
        }
        var fees = remote.Select(part => (part, fee: Cost(work, part))).OrderByDescending(pair => pair.fee).ToList();
        int cost = (int)Math.Min(int.MaxValue, fees.Sum(pair => (long)pair.fee));
        var state = work.realm.GetOrCreate().exclave_maintenance ??= new ExclaveMaintenanceData();
        double now = World.world.getCurWorldTime();
        int money = work.realm.GetMoney();
        var fiscal = TreasurySystem.Report(work.realm);
        bool evidence = fiscal.months >= 12 && state.last_settled >= 0d && now >= state.last_settled &&
            Date.getYearsSince(state.last_settled) >= 1;
        // 建设、科研投资和追回赃款不影响经常收支。飞地维护另行比较，避免重复计算。
        state.domestic_balance = fiscal.operating_balance + fiscal.maintenance_expense;
        state.weak_years = evidence && ExclaveMaintenanceRules.FiscalPressure(money, cost, state.domestic_balance)
            ? Math.Min(100, state.weak_years + 1) : 0;
        state.last_settled = now;
        state.annual_cost = cost; state.zones = remote.Sum(part => part.Count);
        state.paid = Math.Min(Math.Max(0, money), cost); state.unpaid = cost - state.paid;
        if (state.paid > 0) work.realm.SubMoney(state.paid, TreasuryCategory.Maintenance);
        state.treasury_after = work.realm.GetMoney();
        if (!ExclaveMaintenanceRules.ShouldRelease(state.weak_years, evidence, work.realm.hasEnemies())) return;
        // 每年最多放走一个连通片，先处理后勤负担最大的一片：整片自立(以前交接给接壤的邻国)
        foreach (var pair in fees)
            if (Secede(work, pair.part)) { state.weak_years = 0; break; }
    }

    private static int Cost(Audit work, List<TileZone> part)
    {
        var home = work.capital.getTile();
        double households = 0d, distance = 0d;
        bool overseas = false;
        foreach (var grouping in part.GroupBy(zone => zone.city))
        {
            City city = grouping.Key;
            households += CityPopulationSystem.Households(city) * (double)grouping.Count() / Math.Max(1, city.zones.Count);
            WorldTile tile = grouping.First().centerTile;
            if (tile == null) continue;
            distance = Math.Max(distance, Math.Sqrt((double)(tile.x - home.x) * (tile.x - home.x) +
                                                   (double)(tile.y - home.y) * (tile.y - home.y)));
            overseas |= !tile.isSameIsland(home);
        }
        return ExclaveMaintenanceRules.AnnualCost(part.Count, households, distance, overseas);
    }

    // 中央正在与外族(不同族的国家)打仗：外敌当前
    private static bool AtWarWithForeigners(Kingdom core)
    {
        string own = CultureService.GetRealmCulture(core);
        foreach (War war in core.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            Kingdom enemy = war.main_attacker == core || war.isAttacker(core) ? war.main_defender : war.main_attacker;
            string theirs = CultureService.GetRealmCulture(enemy);
            if (CultureService.IsValidCulture(own) && CultureService.IsValidCulture(theirs) && !CultureService.SameKin(own, theirs)) return true;
        }
        return false;
    }

    // 正统崩坏：都城在本帝国法理之外、或远在中央控制范围之外的成员国一律自立(正在与中央交战、神力拉入保护期内的不算)
    private static void ReleaseDistantMembers(Layer.Empire empire, Kingdom core)
    {
        // 周室(西周、春秋)：礼崩乐坏、时代下移，诸侯不各自独立(见 ZhouEraSystem.DeclineInstead)
        if (ZhouEraSystem.DeclineInstead(empire)) return;
        // 华夏王朝：各省改世袭军府、名义上仍奉天子，争的是挟天子(见 HegemonCourt)；只有鞭长莫及的羁縻之地照旧离开
        bool warlords = HegemonCourt.HoldsTogether(empire);
        EmpireCore own = EmpireCoreManager.Get(empire);
        var gone = new List<Kingdom>();
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (member?.data == null || member.isRekt() || member == core || member.capital == null || member.isInWarWith(core) ||
                MembershipCooldown.ManualJoinActive(member) || AncientWarfareCompatibility.Owns(member)) continue;
            // 剧本的地方实力派(川军、马家军……)：中央正与外族交战时不自立(1937 剧本开局两年民国正统跌破，十四个地方实力派全散了)
            if (member.GetOrCreate().scenario_autonomy && AtWarWithForeigners(core)) continue;
            if (warlords && !JimiSystem.IsJimiAdministration(member) || HegemonCourt.IsLord(member)) continue;
            bool outside = own != null && member.capital.GetEmpireCore() != own;
            if (!outside && !AdministrativeControlSystem.OutOfReach(core, member.capital)) continue;
            member.FinishedSelfPlot();
            empire.leave(member, true, false);
            if (member.IsInEmpire()) continue;
            // 鞭长莫及、各自独立记在各国之主身上(量刑天平的叛逆砝码)
            EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteSecession(member);
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(member);
            gone.Add(member);
        }
        if (gone.Count == 0) return;
        UpheavalGuard.Mark(empire, "正统崩坏，远方诸侯自立", detail: $"走 {gone.Count} 国");
        string names = string.Join(LM.Get("list_separator"), gone.Take(6).Select(member => member.GetKingdomName())) + (gone.Count > 6 ? string.Format(LM.Get("realm_list_more"), gone.Count) : "");
        string text = string.Format(LM.Get("faltering_members_history"), empire.GetEmpireName(), empire.Legitimacy, names);
        empire.RecordHistory(directContent: text);
        TranslateHelper.LogMajor(text, core);
        LogService.LogInfo($"[EmpireCraft][正统崩坏] {empire.GetEmpireName()}(正统{empire.Legitimacy}) 法理之外、鞭长莫及的成员自立：" +
                           string.Join(LM.Get("list_separator"), gone.Select(member => member.GetKingdomName())));
    }

    // 挨着敌国。敌我按整个帝国的仗算(见 FrontSystem.Hostile)：以前只认成员国自己的仗，四周是敌国行省的飞地打着仗就自立了
    private static bool Front(City city, Kingdom realm)
    {
        foreach (City next in (IEnumerable<City>)city.neighbours_cities ?? Array.Empty<City>())
            if (next?.kingdom != null && !next.isRekt() && (FrontSystem.Hostile(next.kingdom, city.kingdom) || FrontSystem.Hostile(next.kingdom, realm)))
                return true;
        return false;
    }

    // 这一片里的城；今年动不得的返回空
    private static List<City> Movable(Audit work, List<TileZone> part)
    {
        var zones = new HashSet<TileZone>(part);
        // 别处的城落在这片里的零碎地块不算
        var cities = part.Where(zone => zone.city != null).GroupBy(zone => zone.city)
            .Where(group => group.Count() >= RealmContinuity.Fragment || group.Count() * 2 > group.Key.zones.Count(zone => zone.tiles_with_ground > 0))
            .Select(group => group.Key).ToList();
        if (cities.Count == 0) return null;
        // 神力拉入未满期的成员不走(见 MembershipCooldown)；挨着敌国(前线上)、被占领的今年不动；城的地跨了几片的不动，
        // 只在外头零星几块的照动(以前城外有一块碎地就年年不动，盛唐开局的飞地留了十几年)。
        // 以前只要在打仗就不动，帝国常年有仗，远方的飞地就年年留着(用户 2026-10-27 截图拜占庭远在东方的行省)
        if (cities.Any(city => !Valid(city, work.realm) || city == work.realm.capital || Front(city, work.realm) ||
                               city.GetOrCreate().OccupiedStatus.Count > 0 || MembershipCooldown.ManualJoinActive(city.kingdom) ||
                               city.zones.Count(zone => zone.tiles_with_ground > 0 && !zones.Contains(zone)) >= RealmContinuity.Fragment)) return null;
        return cities;
    }

    // 一片飞地四面都是同一家的地：整片划给这一家，里头的成员国随城一并没了；返回是否划走了
    private static bool HandOver(Audit work, List<TileZone> part)
    {
        Kingdom lord = EnclosedSubjects.Encloser(part, ProvinceRules.Config.enclosed_share);
        // 围着的是自家的从属国：不倒贴给它。「禁止AI归附」开着不划
        if (lord == null || Realm(lord) == work.realm || EnclosedSubjects.Head(lord) == EnclosedSubjects.Head(work.realm) ||
            FrontSystem.Hostile(lord, work.realm) || AncientWarfareCompatibility.Owns(lord) || DiplomacyLaws.VassalBlocked) return false;
        List<City> cities = Movable(work, part);
        if (cities == null) return false;
        // 西方一代只取一块王国法理：整国都在这片里的照吞并的规矩
        var whole = cities.Select(city => city.kingdom).Distinct().Where(owner => owner != work.realm && owner.cities.All(cities.Contains)).ToList();
        if (whole.Any(owner => !WesternRealm.MayTakeRealm(lord, owner))) return false;
        string names = string.Join(LM.Get("list_separator"), cities.Select(city => city.data.name));
        Layer.Empire empire = EnclosedSubjects.ReceivingEmpire(lord);
        string receiver = empire?.GetEmpireName() ?? lord.GetKingdomName();
        EnclosedSubjects.Transfer(cities, lord, empire);
        string text = string.Format(LM.Get("exclave_handover_history"), work.realm.GetKingdomName(), names, receiver);
        EventRecorder.Record(work.realm.GetEmpire(), logKingdom: work.realm, text: text);
        EventRecorder.Record(lord, text);
        LogService.LogInfo($"[EmpireCraft][飞地划归] {work.realm.GetKingdomName()} 的飞地 {names}({cities.Count}城) 四面都在 {receiver} 境内，划归 {receiver}");
        return true;
    }

    // 一片飞地整片自立：整个在这片里的成员国连国离开帝国，其余的城按原属国各自由当地首领立国；返回是否走了
    private static bool Secede(Audit work, List<TileZone> part)
    {
        List<City> cities = Movable(work, part);
        if (cities == null) return false;
        var gone = new List<string>();
        foreach (var group in cities.GroupBy(city => city.kingdom).ToList())
        {
            Kingdom owner = group.Key;
            var held = new HashSet<City>(group);
            if (owner != work.realm && owner.cities.All(held.Contains))
            {
                Layer.Empire empire = owner.GetEmpire();
                owner.FinishedSelfPlot();
                empire?.leave(owner, true, false);
                if (owner.IsInEmpire()) continue;
                EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(owner);
                gone.Add(owner.GetKingdomName());
                continue;
            }
            // 原属国的都城在这片里、别处还有城：都城不动，其余的走
            List<City> cluster = group.Where(city => city != owner.capital)
                .OrderByDescending(city => city.CountLivingPopulation()).ThenBy(city => city.id).ToList();
            if (cluster.Count == 0) continue;
            Kingdom local = AdministrativeControlSystem.ReleaseToLocal(work.realm, cluster, _ => "independent", out _);
            if (local != null) gone.Add(local.GetKingdomName());
        }
        if (gone.Count == 0) return false;
        string names = string.Join(LM.Get("list_separator"), cities.Select(city => city.data.name));
        EventRecorder.Record(work.realm.GetEmpire(), logKingdom: work.realm, text: string.Format(
            LM.Get("exclave_independence_history"), work.realm.GetKingdomName(), names, string.Join(LM.Get("list_separator"), gone)));
        LogService.LogInfo($"[EmpireCraft][飞地独立] {work.realm.GetKingdomName()} 的飞地 {names} 自立为 {string.Join("、", gone)}");
        return true;
    }
}
