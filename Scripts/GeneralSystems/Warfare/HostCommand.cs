using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大军主将(用户 2026-12-23 "中央部队集结后要设立一个主将")：几支军合成一路就拜一位主将节制——
//   · 三种大军：远征军会合后开拔(ExpeditionSystem)、平叛的中央大军开拔(SuppressionSystem)、打大国前在边境集结完毕(WarMuster)；
//   · 人选：各军统领里兵略最好的，名将在先；全国统帅没领别的大军时也算一个。都没有就从朝中挑。君主不当主将，他亲征自有统帅之位；
//   · 效果：所统各军战力按主将的兵略加成(乘在统领的才能上，见 FrontSystem.GeneralFactor)；部将立功，主将也记一份(见 WarHonors)；
//   · 主将死了、下狱、投了别国的下个月另拜；仗打完撤去。
// 数值在根目录 WarHonorsRules.json
public static class HostCommand
{
    private static readonly Dictionary<long, HostArmy> ByCorps = new();
    private static bool _ready;

    public static void Reset()
    {
        ByCorps.Clear();
        _ready = false;
    }

    private static void Index()
    {
        ByCorps.Clear();
        _ready = true;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && kingdom.GetOrCreate().war_hosts is { Count: > 0 } hosts)
                foreach (HostArmy host in hosts)
                    foreach (long id in host.corps) ByCorps[id] = host;
    }

    public static HostArmy Of(CorpsData corps)
    {
        if (corps == null || World.world?.kingdoms == null) return null;
        if (!_ready) Index();
        return ByCorps.TryGetValue(corps.id, out HostArmy host) ? host : null;
    }

    public static PersonView Marshal(HostArmy host) => host == null ? default : PersonView.Of(host.marshal_actor, host.marshal_identity);

    public static float Factor(CorpsData corps) =>
        Marshal(Of(corps)) is { Alive: true } marshal ? WarHonorsRules.Config.Marshal(marshal.Stat("warfare")) : 1f;

    // 界面上的一行："行营都总管 某某"；不在大军里、主将出缺为空
    public static string Line(CorpsData corps) =>
        Of(corps) is { } host && Marshal(host) is { Alive: true } marshal ? LM.Get(host.title) + " " + marshal.Name : null;

    // 几支军合成一路：拜主将。只有一支的不拜；这几支原来归别的大军的改归这一路
    public static void Form(Kingdom core, IEnumerable<CorpsData> troops, City target, bool rebellion)
    {
        try
        {
            List<CorpsData> list = troops.Where(corps => corps != null && !corps.militia && corps.strength >= 1f).ToList();
            if (core?.data == null || core.isRekt() || list.Count < 2) return;
            var data = core.GetOrCreate();
            List<HostArmy> hosts = data.war_hosts ??= new List<HostArmy>();
            foreach (HostArmy other in hosts) other.corps.RemoveAll(id => list.Any(corps => corps.id == id));
            hosts.RemoveAll(other => other.corps.Count == 0);
            var host = new HostArmy
            {
                corps = list.Select(corps => corps.id).ToList(), target = target?.data?.id ?? -1L, since = World.world.getCurWorldTime(),
                title = WarCommandSystem.MarshalTitle(core, rebellion)
            };
            hosts.Add(host);
            _ready = false;
            Appoint(core, host, list);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][主将] {core?.GetKingdomName()} 拜将出错：{exception}");
        }
    }

    private static void Appoint(Kingdom core, HostArmy host, List<CorpsData> troops)
    {
        PersonView best = default;
        float top = float.MinValue;
        void Consider(PersonView person)
        {
            if (!Fit(core, person) || Leads(core, person, host)) return;
            float score = Score(person);
            if (score <= top) return;
            top = score;
            best = person;
        }
        // 骑士团、雇来的佣兵团归主将节制，团长自己不当主将
        foreach (CorpsData corps in troops)
            if (corps.order_id < 0) Consider(CorpsSystem.GeneralView(corps));
        Consider(WarCommandSystem.CommanderPerson(core));
        if (!best.Alive) Consider(WarCommandSystem.BestGeneral(core));
        if (!best.Alive) return;
        host.marshal_actor = best.Id;
        host.marshal_identity = best.Identity?.id ?? -1L;
        string where = World.world.cities.get(host.target) is { data: not null } city ? city.GetCityName() : core.GetKingdomName(), title = LM.Get(host.title);
        FrontSystem.Log(core, string.Format(LM.Get("host_marshal_appointed"), best.Name, title, troops.Count, where));
        best.Note(string.Format(LM.Get("personal_history_host_marshal"), title, troops.Count, where), major: true);
        LogService.LogInfo($"[EmpireCraft][主将] {core.GetKingdomName()} 拜 {best.Name} 为{title}，统{troops.Count}支{troops.Sum(corps => corps.strength):0}人赴 {where}，兵略{best.Stat("warfare")}");
    }

    private static float Score(PersonView person)
    {
        WarHonorsRules rules = WarHonorsRules.Config;
        TalentRecord talent = FamousTalentSystem.OfActorId(person.Id);
        return person.Stat("warfare") + (talent == null ? 0f : talent.rank >= TalentRank.Pillar ? rules.talent_pillar : rules.talent_fine);
    }

    private static bool Fit(Kingdom core, PersonView person) =>
        person.Alive && person.Id > 0 && person.Adult && !person.IsKing && !CorpsSystem.OutOfCommand(person) &&
        person.Kingdom is Kingdom home && FrontSystem.Realm(home) == core;

    // 已经是另一路大军的主将
    private static bool Leads(Kingdom core, PersonView person, HostArmy except) =>
        core.GetOrCreate().war_hosts?.Any(host => host != except && (host.marshal_actor == person.Id ||
            host.marshal_identity > 0 && host.marshal_identity == person.Identity?.id)) == true;

    // 每月(见 WarCommandSystem.MonthTick)：没了的军除名，主将出缺另拜；太平了撤去
    public static void MonthTick(Kingdom core, bool war)
    {
        var data = core.GetOrCreate();
        if (data.war_hosts == null) return;
        _ready = false;
        if (war)
        {
            Dictionary<long, CorpsData> standing = CorpsSystem.All().Where(entry => FrontSystem.Realm(entry.kingdom) == core)
                .GroupBy(entry => entry.corps.id).ToDictionary(group => group.Key, group => group.First().corps);
            foreach (HostArmy host in data.war_hosts)
            {
                host.corps.RemoveAll(id => !standing.TryGetValue(id, out CorpsData corps) || corps.strength < 1f);
                if (host.corps.Count > 0 && !Fit(core, Marshal(host))) Appoint(core, host, host.corps.Select(id => standing[id]).ToList());
            }
            data.war_hosts.RemoveAll(host => host.corps.Count == 0);
        }
        else data.war_hosts.Clear();
        if (data.war_hosts.Count == 0) data.war_hosts = null;
    }
}
