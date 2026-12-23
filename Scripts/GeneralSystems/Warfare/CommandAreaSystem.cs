using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 都督区(用户 2026-12-16 "那种三镇节度使这种我要怎么实现""都督天下诸军事这种呢"，定并进军队整合一起做)：
// 军权和地盘分开——一人统几国的兵，各国的城、税、官照旧，不并成一国。数值在根目录 CommandRules.json。
//   · 兼镇：听调遣的成员国边患重时，朝廷叫其中有威望、会打仗的一位国君(节度使、都护一类)兼统相邻几国的兵。
//     太平时几国的兵屯进他的大营(见 CorpsAttachment)，打仗时各军按他的兵略加成；
//   · 都督诸军：权臣当国时自任，或幼主在位又逢大战时拜统帅充任，全国听调遣的兵都归他：挂帅的就是他(见 WarCommandSystem)，
//     本人是权臣的，专权进度逐年加快；
//   · 跋扈：兼镇的每年随兵力占比、野心、欠饷涨，君上压得住就涨得慢甚至回落。到 refuse_from 不奉诏出征(见 WarScopeSystem)；
//     本人死了，跋扈够深的由本国新君自立留后，边患没平的由朝廷叫新任接掌，否则还镇；
//   · 收场：朝廷要削权，肯听的还镇，不肯的就反；跋扈到顶、兵力够，自己也会反。起兵带本国脱离帝国，属镇按跋扈深浅各有机会跟着走，
//     带着城和兵并进来。都督诸军的随权臣下台、战事平息、君主成年而罢。
// 只在古代君主政体里有(regimes)；幕府将军、苏丹另有机制(见 MilitaryRegency)，不再另立都督诸军。
public static partial class CommandAreaSystem
{
    private const string Tag = "[EmpireCraft][都督]";
    private static readonly Dictionary<long, CommandAreaData> ByMember = new();
    private static readonly Dictionary<long, float> Factors = new();
    private static double _lastScan = -1d;

    public static void Reset()
    {
        ByMember.Clear();
        Factors.Clear();
        _lastScan = -1d;
    }

    #region 读

    // 这国的兵归哪个兼镇的都督统；没有为空。刚亡的国数据已经清掉，连编号都取不得，这几处都先核对(画地图的会拿着亡国来问)
    public static CommandAreaData AreaOf(Kingdom kingdom) =>
        kingdom?.data != null && ByMember.TryGetValue(kingdom.id, out CommandAreaData area) ? area : null;

    public static bool SameArea(Kingdom a, Kingdom b) => AreaOf(a) is CommandAreaData area && area == AreaOf(b);

    // 国家图层上一个兼镇画成一家(同色、没有内界、共用一块写「某某军」的铭牌)：属镇都当作主镇；没有兼镇的就是它自己。
    // 只管显示，点选、悬停、统计仍按各国。月中有谁脱离了帝国，名单要到下月才理，这里当场核对
    public static Kingdom MapSeat(Kingdom kingdom)
    {
        if (kingdom?.data == null || ByMember.Count == 0 || !ByMember.TryGetValue(kingdom.id, out CommandAreaData area) ||
            kingdom.id == area.seat_kingdom_id) return kingdom;
        Kingdom seat = World.world.kingdoms.get(area.seat_kingdom_id);
        return Alive(seat) && Alive(kingdom) && seat.GetEmpire() is Empire empire && kingdom.GetEmpire() == empire &&
               empire.CoreKingdom != kingdom && empire.CoreKingdom != seat
            ? seat
            : kingdom;
    }

    // 画成一家的各镇(主镇在前)；不是兼镇为空
    public static List<Kingdom> MapMembers(Kingdom kingdom)
    {
        if (AreaOf(kingdom) is not CommandAreaData area) return null;
        Kingdom seat = World.world.kingdoms.get(area.seat_kingdom_id);
        if (!Alive(seat)) return null;
        List<Kingdom> members = area.members.Select(id => World.world.kingdoms.get(id))
            .Where(member => Alive(member) && member != seat && MapSeat(member) == seat).ToList();
        if (members.Count == 0) return null;
        members.Insert(0, seat);
        return members.Contains(kingdom) ? members : null;
    }

    // 兼镇的军号：主镇本来就叫某某军的照写，别的按主镇之名加「军」
    public static string MapName(Kingdom seat)
    {
        string name = seat?.GetKingdomName() ?? "";
        // 受了封的是国，不加「军」
        if (HegemonCourt.RankOf(seat) >= HegemonRules.StageDuke) return name;
        string suffix = LM.Get("command_area_suffix");
        return name.Length == 0 || name.EndsWith(suffix, StringComparison.Ordinal) ? name : name + suffix;
    }

    public static bool Refuses(Kingdom kingdom) => AreaOf(kingdom) is CommandAreaData area && area.defiance >= CommandRules.Config.refuse_from;

    // 兼镇都督的兵略加成(同战时统帅的算法)；没有为 1
    public static float Factor(Kingdom kingdom) => kingdom?.data != null && Factors.TryGetValue(kingdom.id, out float factor) ? factor : 1f;

    public static PersonView HolderOf(CommandAreaData area)
    {
        PersonalClanIdentity person = area == null || area.holder_identity_id <= 0 ? null : SpecificClanManager.getPerson(area.holder_identity_id);
        return person != null && person.is_alive ? PersonView.Of(person) : default;
    }

    public static CommandAreaData SupremeOf(Empire empire) => empire?.data?.command_areas?.FirstOrDefault(area => area.supreme);

    // 都督诸军的这个人(挂帅用)
    public static PersonView SupremeHolder(Kingdom core) =>
        core?.GetEmpire() is Empire empire && empire.CoreKingdom == core ? HolderOf(SupremeOf(empire)) : default;

    public static List<Kingdom> MembersOf(Empire empire, CommandAreaData area) => area.supreme
        ? empire.kingdoms_list.Where(kingdom => Alive(kingdom) && (kingdom == empire.CoreKingdom || EmpirePeacePatch.Obeys(empire, kingdom))).ToList()
        : area.members.Select(id => World.world.kingdoms.get(id)).Where(kingdom => Alive(kingdom) && kingdom.GetEmpire() == empire).ToList();

    public static float Troops(IEnumerable<Kingdom> kingdoms) =>
        kingdoms.Sum(kingdom => CorpsSystem.Of(kingdom).Where(corps => !corps.militia && corps.order_id < 0).Sum(corps => Mathf.Max(0f, corps.strength)));

    // 头衔：本文化 → 制度线 → 通用
    public static string TitleOf(Empire empire, CommandAreaData area)
    {
        Kingdom seat = area.supreme ? empire.CoreKingdom : World.world.kingdoms.get(area.seat_kingdom_id);
        string key = WarCommandSystem.Resolve(seat ?? empire.CoreKingdom, "command_title", new[] { area.supreme ? "supreme" : "regional" }) ??
                     (area.supreme ? "command_title_generic_supreme" : "command_title_generic_regional");
        return area.supreme ? LM.Get(key) : string.Format(LM.Get(key), LM.Get("command_count_" + Mathf.Clamp(area.members.Count, 2, 6)));
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    #endregion

    #region 每月、每年

    // 每月分派前理一遍：谁在哪一区、都督的加成。走了的、亡了的除名，不足两国的撤
    public static void Refresh()
    {
        ByMember.Clear();
        Factors.Clear();
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            List<CommandAreaData> areas = empire?.data?.command_areas;
            if (areas == null || areas.Count == 0 || empire.isRekt() || empire.IsArchived()) continue;
            areas.RemoveAll(area => area == null || !area.supreme && Shrink(empire, area));
            foreach (CommandAreaData area in areas.Where(area => !area.supreme)) Register(area);
        }
    }

    private static bool Shrink(Empire empire, CommandAreaData area)
    {
        area.members.RemoveAll(id => World.world.kingdoms.get(id) is not Kingdom kingdom || !Alive(kingdom) || kingdom.GetEmpire() != empire ||
                                     kingdom == empire.CoreKingdom);
        return area.members.Count < CommandRules.Config.area_min_members || !area.members.Contains(area.seat_kingdom_id);
    }

    private static void Register(CommandAreaData area)
    {
        PersonView holder = HolderOf(area);
        float factor = holder.Alive ? WarCommandSystem.BonusOf(holder) : 1f;
        foreach (long id in area.members)
        {
            ByMember[id] = area;
            Factors[id] = factor;
        }
    }

    public static void TryYearlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR || !CorpsSystem.Enabled) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        Yearly.StartEach(() => ModClass.EMPIRE_MANAGER.ToList(), empire =>
        {
            try
            {
                if (empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom)) Scan(empire);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} 年结出错：{exception}");
            }
        });
    }

    private static readonly YearlySlices Yearly = new("年度扫描·都督·分帧");

    private static bool Eligible(Empire empire) =>
        !ModernStability.IsModern(empire.CoreKingdom) && !RepublicSystem.IsRepublic(empire) && empire.HasEmperorPerson() &&
        CommandRules.Config.regimes.Contains(empire.CoreKingdom.GetRegime()?.type.ToString() ?? "");

    private static void Scan(Empire empire)
    {
        if (!Eligible(empire))
        {
            if (empire.data.command_areas?.Count > 0) empire.data.command_areas.Clear();
            return;
        }
        empire.data.command_areas ??= new List<CommandAreaData>();
        ScanSupreme(empire);
        foreach (CommandAreaData area in empire.data.command_areas.Where(area => !area.supreme).ToList()) ScanRegional(empire, area);
        TryGrant(empire);
        Refresh();
    }

    // 君上一年压得住多少：看君主贤愚，幼主、被挟制的压不住；帝国里的看皇帝，独立的国看本国之君
    internal static float Grip(Kingdom kingdom)
    {
        if (kingdom.GetEmpire() is Empire empire) return Grip(empire);
        PersonView ruler = kingdom.RulerPerson();
        return RulerQualitySystem.IsMinor(ruler) ? 0f : GripOf(RulerQualitySystem.Of(ruler));
    }

    private static float GripOf(RulerQualitySystem.Grade grade) => CommandRules.Config.grip.TryGetValue(grade.ToString(), out float grip) ? grip : 0f;

    private static float Grip(Empire empire)
    {
        if (empire.data.is_been_controlled || RulerQualitySystem.IsMinor(empire.EmperorPerson)) return 0f;
        return GripOf(RulerQualitySystem.Of(empire));
    }

    internal static bool Ambitious(PersonView person) =>
        person.HasTrait("ambitious") || AmbitionSystem.Wants(person, AmbitionSystem.Throne);

    #endregion

    #region 兼镇

    private static void ScanRegional(Empire empire, CommandAreaData area)
    {
        CommandRules rules = CommandRules.Config;
        Kingdom seat = World.world.kingdoms.get(area.seat_kingdom_id);
        if (Shrink(empire, area) || !Alive(seat))
        {
            empire.data.command_areas.Remove(area);
            return;
        }
        PersonView holder = HolderOf(area), ruler = seat.RulerPerson();
        if (!holder.Alive || ruler.Identity == null || ruler.Identity.id != area.holder_identity_id)
        {
            // 都督没了(死了、调走了)：跋扈够深的本镇自立留后
            // 边患没平的，朝廷叫新任接掌
            // 霸府时局里(见 HegemonCourt)朝廷说了不算，本镇新君一律自为留后，年幼的也是
            bool era = HegemonCourt.Active(empire) && ruler.Alive && ruler.Identity != null;
            bool usurped = era || area.defiance >= rules.defiance_inherit;
            if (!era && !Fit(ruler) || !usurped && FrontSystem.BorderDanger(seat) < rules.camp_threat)
            {
                Dissolve(empire, area, holder, "command_lapsed_history");
                return;
            }
            area.holder_identity_id = ruler.Identity.id;
            area.since = World.world.getCurWorldTime();
            area.defiance *= usurped ? 0.8f : 0.5f;
            EventRecorder.Record(empire, string.Format(LM.Get(usurped ? "command_inherited_history" : "command_succeeded_history"), ruler.Name,
                TitleOf(empire, area)), ruler, seat);
            holder = ruler;
        }
        if (HegemonCourt.Figurehead(empire)) return;
        List<Kingdom> members = MembersOf(empire, area);
        float own = Troops(members), centre = Troops(new[] { empire.CoreKingdom });
        float all = Troops(empire.kingdoms_list.Where(Alive));
        bool ambitious = Ambitious(holder);
        float grip = Grip(empire);
        area.defiance = Mathf.Clamp(area.defiance + rules.Defiance(all <= 0f ? 0f : own / all, ambitious,
            seat.GetOrCreate().corps_pay_shortfall, grip), 0f, 100f);
        if (rules.MayRebel(area.defiance, own, centre) && UnityEngine.Random.value < rules.rebel_chance &&
            Rebel(empire, area, holder, "command_rebel_history")) return;
        // 外敌当前，朝廷先不动他；都督趁乱起兵不受这条管
        if (empire.CoreKingdom.hasEnemies() || area.defiance < rules.trim_from || UnityEngine.Random.value >= 0.05f + grip * 0.03f) return;
        if (UnityEngine.Random.value < rules.Resist(area.defiance, own, centre, ambitious) &&
            Rebel(empire, area, holder, "command_trim_rebel_history")) return;
        Dissolve(empire, area, holder, "command_trimmed_history");
    }

    private static void Dissolve(Empire empire, CommandAreaData area, PersonView holder, string text)
    {
        string title = TitleOf(empire, area);
        empire.data.command_areas.Remove(area);
        Kingdom seat = World.world.kingdoms.get(area.seat_kingdom_id);
        string name = holder.Exists ? holder.Name : SpecificClanManager.getPerson(area.holder_identity_id)?.name ?? seat?.GetKingdomName() ?? "";
        EventRecorder.Record(empire, string.Format(LM.Get(text), name, title), holder, Alive(seat) ? seat : empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {empire.GetEmpireName()} {name} 卸 {title}(跋扈 {area.defiance:0})");
    }

    // 加授：边患最重的几国里挑一位国君，兼统相邻、也听调遣的几国
    private static void TryGrant(Empire empire)
    {
        CommandRules rules = CommandRules.Config;
        if (HegemonCourt.Figurehead(empire)) return;
        List<Kingdom> free = Free(empire);
        if (free.Count < rules.area_min_members ||
            empire.data.command_areas.Count(area => !area.supreme) >= rules.AreaLimit(empire.kingdoms_list.Count) ||
            UnityEngine.Random.value >= rules.grant_chance) return;
        var candidates = new List<(Kingdom kingdom, PersonView ruler, float score)>();
        foreach (Kingdom kingdom in free)
        {
            PersonView ruler = kingdom.RulerPerson();
            if (!Fit(ruler)) continue;
            float danger = FrontSystem.BorderDanger(kingdom);
            if (danger < rules.grant_threat || Troops(new[] { kingdom }) < 1f) continue;
            candidates.Add((kingdom, ruler, Merit(ruler, danger)));
        }
        foreach (var (kingdom, ruler, _) in candidates.OrderByDescending(entry => entry.score))
        {
            List<Kingdom> neighbours = Beside(kingdom).Where(free.Contains)
                .OrderByDescending(FrontSystem.BorderDanger).Take(rules.area_max_members - 1).ToList();
            if (neighbours.Count + 1 < rules.area_min_members) continue;
            // 边上不吃紧的只凑够两镇，吃紧的才多领
            if (neighbours.Count > 1)
                neighbours = neighbours.Take(1).Concat(neighbours.Skip(1).Where(other => FrontSystem.BorderDanger(other) >= rules.camp_threat)).ToList();
            Grant(empire, kingdom, ruler, neighbours);
            return;
        }
    }

    private static float Merit(PersonView ruler, float danger) => ruler.Stat("warfare") * 2f + Mathf.Min(60f, ruler.Renown * 0.05f) + danger * 10f;

    // 强镇自领邻镇(霸府时局，见 HegemonCourt)：target 原来在别区的先划出来；满 limit 镇、君主年幼的不成
    public static bool Enlist(Empire empire, Kingdom seat, Kingdom target, int limit)
    {
        if (!Alive(seat) || !Alive(target) || seat == target || seat.GetEmpire() != empire || target.GetEmpire() != empire ||
            !Fit(seat.RulerPerson()) || !Eligible(empire)) return false;
        List<CommandAreaData> areas = RegionalOf(empire);
        CommandAreaData area = areas.FirstOrDefault(entry => entry.seat_kingdom_id == seat.id);
        if (area != null && (area.members.Count >= limit || area.members.Contains(target.id)) ||
            areas.Any(entry => entry != area && entry.seat_kingdom_id != target.id && entry.members.Contains(seat.id))) return false;
        Detach(empire, target);
        if (area == null) Grant(empire, seat, seat.RulerPerson(), new List<Kingdom> { target }, "hegemon_adopt_history");
        else
        {
            area.members.Add(target.id);
            EventRecorder.Record(empire, string.Format(LM.Get("hegemon_adopt_history"), seat.RulerPerson().Name, TitleOf(empire, area),
                target.GetKingdomName()), seat.RulerPerson(), seat);
        }
        Refresh();
        return true;
    }

    // 划出所在的兼镇；它是主镇、或余下不足两镇的，整区撤掉
    public static void Detach(Empire empire, Kingdom target)
    {
        foreach (CommandAreaData area in RegionalOf(empire).Where(entry => entry.members.Contains(target.id)).ToList())
        {
            area.members.Remove(target.id);
            if (area.seat_kingdom_id == target.id || area.members.Count < CommandRules.Config.area_min_members) empire.data.command_areas.Remove(area);
        }
        Refresh();
    }

    // 整国并入另一国：城和军都过去(归附而兼镇已满、受禅后并入旧京畿，见 HegemonCourt)
    public static int Merge(Kingdom from, Kingdom to)
    {
        if (!Alive(from) || !Alive(to) || from == to) return 0;
        // 军先记下：城走光了国就亡了，军的名单跟着没了
        List<CorpsData> corps = CorpsSystem.Of(from).Where(entry => !entry.militia && entry.order_id < 0).ToList();
        foreach (City city in from.cities.Where(city => city?.data != null && !city.isRekt()).ToList()) city.joinAnotherKingdom(to);
        float men = 0f;
        foreach (CorpsData entry in corps)
        {
            men += entry.strength;
            City home = CorpsSystem.Home(entry);
            CorpsSystem.Transfer(entry, from, to, home != null && home.kingdom == to ? home : to.capital);
        }
        return Mathf.RoundToInt(men);
    }

    public static CommandAreaData Grant(Empire empire, Kingdom seat, PersonView holder, List<Kingdom> others,
        string text = "command_granted_history")
    {
        var area = new CommandAreaData
        {
            holder_identity_id = holder.Identity.id, seat_kingdom_id = seat.id, since = World.world.getCurWorldTime(),
            members = new[] { seat }.Concat(others).Select(kingdom => kingdom.id).ToList()
        };
        (empire.data.command_areas ??= new List<CommandAreaData>()).Add(area);
        Register(area);
        string title = TitleOf(empire, area), lands = string.Join(LM.Get("command_list_separator"),
            new[] { seat }.Concat(others).Select(kingdom => kingdom.GetKingdomName()));
        EventRecorder.Record(empire, string.Format(LM.Get(text), holder.Name, title, lands), holder, seat);
        holder.Note(string.Format(LM.Get("bio_command_granted"), title, lands), major: true);
        LogService.LogInfo($"{Tag} {empire.GetEmpireName()} 以 {holder.Name} 为 {title}：{lands}");
        return area;
    }

    // 起兵：本国脱离帝国，属镇各有机会跟着走(城和兵并进来)，与朝廷开战
    private static bool Rebel(Empire empire, CommandAreaData area, PersonView holder, string text)
    {
        Kingdom rebel = World.world.kingdoms.get(area.seat_kingdom_id), core = empire.CoreKingdom;
        if (!Alive(rebel) || rebel == core || SecessionGate.Forbids("都督起兵", holder.Name)) return false;
        string title = TitleOf(empire, area);
        float follow = CommandRules.Config.Follow(area.defiance);
        List<Kingdom> followers = MembersOf(empire, area).Where(kingdom => kingdom != rebel && UnityEngine.Random.value < follow).ToList();
        empire.leave(rebel, true, true);
        if (rebel.GetEmpire() == empire) return false;
        empire.data.command_areas.Remove(area);
        rebel.RememberRebellionOrigin(empire);
        rebel.ClearAdministrativeTitle();
        rebel.SetKingdomType(KingdomType.default_country_post);
        rebel.GetRegime()?.SetAllowDiplomacy(true);
        rebel.GetRegime()?.SetAllowArmy(true);
        rebel.GetRegime()?.SetAllowSupportCenterArmy(false);
        int men = Mathf.RoundToInt(Troops(new[] { rebel }));
        foreach (Kingdom follower in followers)
        {
            // 军先记下：城走光了国就亡了，军的名单跟着没了
            List<CorpsData> corps = CorpsSystem.Of(follower).Where(entry => !entry.militia && entry.order_id < 0).ToList();
            foreach (City city in follower.cities.Where(city => city?.data != null && !city.isRekt()).ToList())
                city.joinAnotherKingdom(rebel, pRebellion: true);
            foreach (CorpsData entry in corps)
            {
                men += Mathf.RoundToInt(entry.strength);
                City home = CorpsSystem.Home(entry);
                CorpsSystem.Transfer(entry, follower, rebel, home != null && home.kingdom == rebel ? home : rebel.capital);
            }
        }
        War war = DiplomacyHelpers.wars.newWar(rebel, core, WarTypeLibrary.normal);
        if (war != null)
        {
            war.SetEmpireWarType(EmpireWarType.地方独立);
            war.data.name = string.Format(LM.Get("faction_rebellion_war_name"), holder.Name);
        }
        string story = string.Format(LM.Get(text), holder.Name, title, rebel.GetKingdomName(), followers.Count + 1, men);
        EventRecorder.Record(empire, story, holder, rebel);
        TranslateHelper.LogEventMessage(story, rebel);
        holder.Note(story, major: true);
        LogService.LogInfo($"{Tag} 起兵：{story}(跋扈 {area.defiance:0})");
        return true;
    }

    #endregion

    #region 都督诸军

    private static void ScanSupreme(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        CommandAreaData area = SupremeOf(empire);
        PersonView minister = MilitaryRegency.Active(empire) ? default : empire.GetPowerfulMinisterPerson();
        bool dominant = minister.Alive && minister.Identity != null &&
                        (empire.data.is_been_controlled || empire.data.powerful_minister_stage >= Empire.PowerfulMinisterStageDominant);
        bool crisis = !MilitaryRegency.Active(empire) && RulerQualitySystem.IsMinor(empire.EmperorPerson) && core.hasEnemies();
        if (area != null)
        {
            PersonView holder = HolderOf(area);
            bool isMinister = dominant && minister.Identity.id == area.holder_identity_id;
            // 权臣换了人、倒了；战时拜的，战事平息或君主成年就交还(已经成了权臣的不还)
            if (!holder.Alive || holder.IsKing || !isMinister && (!area.wartime || !crisis || dominant))
            {
                string title = TitleOf(empire, area);
                empire.data.command_areas.Remove(area);
                string name = holder.Exists ? holder.Name : SpecificClanManager.getPerson(area.holder_identity_id)?.name ?? "";
                EventRecorder.Record(empire, string.Format(LM.Get("command_supreme_ended_history"), name, title), holder, core);
                area = null;
            }
            else if (isMinister)
            {
                area.wartime = false;
                // 兵权在握，专权日甚
                float all = Troops(empire.kingdoms_list.Where(Alive));
                if (all > 0f && Troops(MembersOf(empire, area)) >= all * CommandRules.Config.supreme_share)
                    empire.data.powerful_minister_progress = Math.Min(100,
                        empire.data.powerful_minister_progress + CommandRules.Config.supreme_progress);
            }
        }
        if (area != null) return;
        PersonView pick = dominant ? minister : crisis ? WarCommandSystem.CommanderPerson(core) : default;
        if (!pick.Alive || pick.Identity == null || pick.IsKing) return;
        area = new CommandAreaData
            { supreme = true, holder_identity_id = pick.Identity.id, since = World.world.getCurWorldTime(), wartime = !dominant };
        empire.data.command_areas.Add(area);
        string rank = TitleOf(empire, area);
        EventRecorder.Record(empire, string.Format(LM.Get(dominant ? "command_supreme_seized_history" : "command_supreme_granted_history"),
            pick.Name, rank), pick, core);
        pick.Note(string.Format(LM.Get("bio_command_supreme"), rank), major: true);
        LogService.LogInfo($"{Tag} {empire.GetEmpireName()} 以 {pick.Name} 为 {rank}({(dominant ? "权臣自任" : "幼主逢战")})");
    }

    #endregion
}
