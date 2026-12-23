using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 异族王朝解体：异族入主的王朝(见 DynastyOrigin)土崩瓦解破局时，不留"名奉天子"的军府，也不等两年里逐省响应——
//   · 异族治下的各省一齐自立，中央直辖的(京畿除外)按王国法理各自立国；
//   · 朝廷只剩本族旧地和京畿，降为普通王国，帝国名号当场作废；
//   · 挨着它的各国由最强的一支领头讨伐；一部分打前朝旗号，日后或共立前朝宗室(见 RighteousEmperor)。
// 数在 LateDynastyRules.json 的 righteous 一节。只在主线程
public static class ForeignCollapse
{
    private const string Tag = "[EmpireCraft][异族王朝解体]";
    private const int NamesShown = 6;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 没有走得了的省、不许自立的返回 false，照旧由一省首义
    public static bool TryShatter(Empire empire)
    {
        if (!LateDynastyRules.Config.righteous.shatter || !DynastyOrigin.Foreign(empire)) return false;
        Kingdom core = empire.CoreKingdom;
        if (!Alive(core) || core.capital == null || SecessionGate.Forbids("异族王朝解体", empire.GetEmpireName())) return false;
        string native = DynastyOrigin.NativeCulture(empire);
        List<Kingdom> leaving = empire.kingdoms_list.Where(member => Alive(member) && member != core && member.capital != null &&
            member.cities?.Count > 0 && !DynastyOrigin.OwnPeople(member.capital, empire, native)).ToList();
        KingdomTitle domain = core.capital.GetTitle();
        List<List<City>> clusters = core.cities.Where(city => city?.data != null && !city.isRekt() && city != core.capital &&
                (domain == null || city.GetTitle() != domain) && !DynastyOrigin.OwnPeople(city, empire, native))
            .GroupBy(city => city.GetTitle()?.id ?? -city.id)
            .Select(group => group.OrderByDescending(city => city.CountLivingPopulation()).ThenBy(city => city.id).ToList()).ToList();
        if (leaving.Count + clusters.Count == 0) return false;

        string name = empire.GetEmpireFullName();
        // 割据的标记、进程先清掉，解散以后就没处清了
        SchismSystem.Absorb(empire);
        var gone = new List<Kingdom>();
        foreach (Kingdom member in leaving)
        {
            member.FinishedSelfPlot();
            empire.leave(member, true, true);
            if (member.IsInEmpire()) continue;
            EmpireLaw.EmpireLawSystem.NoteSecession(member);
            Independent(member);
            gone.Add(member);
        }
        foreach (List<City> cluster in clusters)
        {
            Kingdom local = AdministrativeControlSystem.ReleaseToLocal(core, cluster, _ => "independent", out _);
            if (local != null) gone.Add(local);
        }
        if (gone.Count == 0) return false;

        double now = World.world.getCurWorldTime();
        foreach (Kingdom state in gone) Mark(state, core, now);
        // 早先起事、已经脱离了它的复国军也算在内
        foreach (Kingdom rebel in World.world.kingdoms.ToList())
            if (Alive(rebel) && !rebel.IsInEmpire() && !gone.Contains(rebel) && rebel.HasRebelledAgainst(empire) &&
                !string.IsNullOrWhiteSpace(rebel.GetOrCreate().rebel_banner_name)) Mark(rebel, core, now);
        // 前朝看的是眼下在位的这一朝，要在解散以前打旗号
        foreach (Kingdom state in gone)
            if (UnityEngine.Random.value < LateDynastyRules.Config.righteous.banner_share) RealmNamingSystem.RaiseBanner(state, empire, claim: false);

        string names = string.Join(LM.Get("list_separator"), gone.Take(NamesShown).Select(state => state.GetKingdomName())) +
                       (gone.Count > NamesShown ? string.Format(LM.Get("realm_list_more"), gone.Count) : "");
        string text = string.Format(LM.Get("foreign_shatter_history"), name, names, core.capital.GetCityName());
        UpheavalGuard.Mark(empire, "异族王朝解体", detail: $"走 {gone.Count} 国");
        empire.RecordHistory(directContent: text);
        TranslateHelper.LogMajor(text, core);
        LogService.LogInfo($"{Tag} {name} 出身 {empire.data.dynasty_origin_culture}，治下多是 {native}：{gone.Count} 国自立，" +
                           $"打前朝旗号的 {gone.Count(state => !string.IsNullOrWhiteSpace(state.GetOrCreate().rebel_banner_name))} 支");
        ProvincialCollapseSystem.Absorb(empire, gone.Select(state => state.id), Tag);
        ModClass.EMPIRE_MANAGER?.dissolveEmpire(empire);
        if (Alive(core)) March(gone, core);
        World.world.zone_calculator?.dirtyAndClear();
        return true;
    }

    // 各省成了自掌军政的一国
    internal static void Independent(Kingdom state)
    {
        state.ClearAdministrativeTitle();
        Regimes.Regime regime = state.GetRegime();
        regime?.SetAllowDiplomacy(true);
        regime?.SetAllowArmy(true);
        regime?.SetAllowSupportCenterArmy(false);
        regime?.SetLeaderSelectMethod(Regimes.LeaderSelectMethod.Succession);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(state, afterIndependence: true);
    }

    private static void Mark(Kingdom state, Kingdom court, double now)
    {
        var data = state.GetOrCreate();
        data.shattered_at = now;
        data.shattered_realm = court.id;
    }

    // 挨着 target 的几国合兵一场：最强的领头。已在打的不另开
    internal static void March(IEnumerable<Kingdom> states, Kingdom target)
    {
        List<Kingdom> near = states.Where(state => Alive(state) && state.HasRulerPerson() && state.IsNeighbourWith(target) && !state.isInWarWith(target))
            .OrderByDescending(state => state.GetNationalPower()).ToList();
        if (near.Count == 0) return;
        War war = DiplomacyHelpers.wars.newWar(near[0], target, WarTypeLibrary.normal);
        if (war == null) return;
        foreach (Kingdom state in near.Skip(1)) ZhouEraSystem.JoinSide(war, state, attackerSide: true);
    }
}
