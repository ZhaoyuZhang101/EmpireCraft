using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 制衡远方的强镇(用户 2026-12-21 "那远方的强镇呢""怎么去平衡""补上吧")：
//   · 诏邻镇讨伐：朝廷够不着的强镇，下诏让它的邻镇去打。应不应看下诏的人的威信(天子的威望，有人挟制时是当权者的权威)和交情；
//     应诏的合起来打得过才开战，没人应诏丢脸(见 Decree)；
//   · 授节割地：节度使不会平白被换掉(用户同日 "但是节度使也不可能平白的被换吧")，只有他死了、换了人，继任的要请朝廷授节，
//     朝廷才拿这个当筹码，令他割几座城另置一镇，或者把兼领的镇交出来。威望高、对方弱的才肯；
//     强的抗命自立留后，朝廷要么忍下，要么下诏让邻镇去讨(见 Invest)；
//   · 挟着天子的那一方换人不割(用户同日 "但是挟持天子的没法拆")：授节的诏书就由他下，正好拿来削别人
public static partial class HegemonCourt
{
    // 下诏的人：有人挟制时是当权者，没有就是天子
    private static string Giver(Empire empire, Kingdom holder) => holder?.RulerPerson().Name ?? empire.EmperorPerson.Name;

    // 诏书没人听：天子的威望、当权者的权威
    private static void Snub(Empire empire, Kingdom holder, float amount)
    {
        if (holder == null) AddThrone(empire, -amount);
        else AddAuthority(empire, -amount);
    }

    private static float Prestige(Empire empire, Kingdom holder) =>
        Math.Max(0f, holder == null ? empire.data.hegemon_throne : empire.data.hegemon_authority);

    // 诏邻镇讨伐。defier：抗命的那一镇(见 Invest)；不给就挑够不着、不亲附的里头最强的，每年按机会。开了仗返回 true
    private static bool Decree(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs, Kingdom defier = null)
    {
        EmpireData data = empire.data;
        if (data.hegemon_edict_war_id >= 0 && World.world.wars.get(data.hegemon_edict_war_id) is War going && !going.hasEnded()) return false;
        if (holder == null && !empire.EmperorPerson.Adult || defier == null && UnityEngine.Random.value >= Rules.decree_chance) return false;
        Kingdom giver = holder ?? empire.CoreKingdom;
        List<Kingdom> ours = holder == null ? new List<Kingdom> { giver } : Bloc(empire, holder);
        var others = blocs.Where(entry => (holder == null || !entry.bloc.Contains(holder)) && Alive(entry.seat) && entry.seat.HasRulerPerson()).ToList();
        if (others.Count < 2) return false;
        double average = others.Average(entry => entry.power);
        var target = defier != null
            ? others.FirstOrDefault(entry => entry.bloc.Contains(defier))
            : others.FirstOrDefault(entry => entry.power >= average && !Friendly(entry.seat, giver) && !Busy(entry.bloc) && !ours.Any(member => Borders(entry.bloc, member)));
        if (target.seat == null) return false;
        string lord = target.seat.GetKingdomName();
        var answered = others.Where(entry => entry.seat != target.seat && !Busy(entry.bloc) && entry.seat.RulerPerson().Adult &&
                                             target.bloc.Any(member => Borders(entry.bloc, member)) &&
                                             UnityEngine.Random.value < Rules.AnswerChance(Prestige(empire, holder), Friendly(entry.seat, giver), true))
            .OrderByDescending(entry => entry.power).Take(Rules.call_max).ToList();
        // 抗命的就挨着：朝廷自己的兵也去
        bool near = ours.Any(member => Borders(target.bloc, member)) && !Busy(ours);
        double gathered = answered.Sum(entry => entry.power) + (near ? Power(ours) : 0d);
        War war = answered.Count == 0 || gathered < target.power * Rules.decree_ratio ? null
            : Attack(empire, answered[0].seat, target.seat, answered[0].bloc, target.bloc);
        if (war == null)
        {
            Snub(empire, holder, holder == null ? Rules.decree_snub : Rules.authority_defied);
            Say(empire, empire.EmperorPerson, giver, "hegemon_decree_fail_history", false, Giver(empire, holder), lord);
            return false;
        }
        foreach (var entry in answered.Skip(1))
            foreach (Kingdom member in entry.bloc) ZhouEraSystem.JoinSide(war, member, true);
        if (near)
            foreach (Kingdom member in ours) ZhouEraSystem.JoinSide(war, member, true);
        data.hegemon_edict_war_id = war.data.id;
        foreach (var entry in answered) entry.seat.RulerPerson().AddRenown(Rules.reward_renown);
        Say(empire, empire.EmperorPerson, answered[0].seat, "hegemon_decree_history", true, Giver(empire, holder),
            Join(answered.Select(entry => entry.seat.GetKingdomName()).ToList()), lord);
        return true;
    }

    // 换了节度使的请朝廷授节，一年至多办一家。地动了、开了仗的返回 true
    private static bool Invest(Empire empire, Kingdom holder, List<(Kingdom seat, List<Kingdom> bloc, double power)> blocs)
    {
        Kingdom giver = holder ?? empire.CoreKingdom;
        foreach (var (seat, bloc, power) in blocs)
        {
            PersonView heir = seat.RulerPerson();
            var extra = seat.GetOrCreate();
            long before = extra.hegemon_head_id, now = RulerKeys.Of(seat, heir);
            if (now <= 0 || RulerKeys.Is(seat, heir, before)) continue;
            // 头一回见(旧档、刚成局、新立的镇)只记下；挟着天子的自己给自己授节
            bool plain = before <= 0 || holder != null && bloc.Contains(holder);
            // 正打着仗的，打完再来请
            if (!plain && Busy(bloc)) continue;
            extra.hegemon_head_id = now;
            if (plain) continue;
            List<Kingdom> wings = Wings(bloc, seat);
            if (wings.Count == 0 && Rules.CedeCities(seat.cities?.Count ?? 0) == 0) continue;
            // 他掂量的是朝廷，连同肯替朝廷出力的邻镇
            double weight = holder == null ? empire.CoreKingdom.GetNationalPower() : Power(Bloc(empire, holder));
            weight += 0.5d * blocs.Where(entry => entry.seat != seat && (holder == null || !entry.bloc.Contains(holder)) && bloc.Any(member => Borders(entry.bloc, member)) &&
                                                  Friendly(entry.seat, giver)).Sum(entry => entry.power);
            float chance = Rules.YieldChance(Prestige(empire, holder), power / Math.Max(1d, weight), Friendly(seat, giver));
            string lord = seat.GetKingdomName(), name = heir.Name, who = Giver(empire, holder);
            if (chance < Rules.invest_dare)
            {
                LogService.LogInfo($"{Tag} {name} 继领{lord}：朝廷自知压不住，照授节钺(肯割的机会 {chance:P0})");
                continue;
            }
            if (UnityEngine.Random.value < chance)
            {
                string ceded = wings.Count > 0 ? FreeWings(empire, wings) : Cede(empire, seat);
                if (ceded == null) continue;
                if (holder == null) AddThrone(empire, Rules.throne_gain * 0.5f);
                else AddAuthority(empire, Rules.authority_submit);
                Say(empire, heir, seat, wings.Count > 0 ? "hegemon_invest_release_history" : "hegemon_invest_cede_history", true, name, lord, who, ceded);
                return true;
            }
            Snub(empire, holder, Rules.invest_drop);
            Say(empire, heir, seat, "hegemon_invest_defy_history", true, name, lord, who);
            return UnityEngine.Random.value < Rules.invest_war && Decree(empire, holder, blocs, seat);
        }
        return false;
    }

    // 兼领的各镇(各有各的君主，划得出去的)
    private static List<Kingdom> Wings(List<Kingdom> bloc, Kingdom seat) =>
        bloc.Where(member => member != seat && CommandAreaSystem.MapSeat(member) == seat && member.HasRulerPerson() && !RulerPersonText.SameRuler(member, seat)).ToList();

    // 交出一半兼领的镇，离主镇远的先交
    private static string FreeWings(Empire empire, List<Kingdom> wings)
    {
        Kingdom seat = CommandAreaSystem.MapSeat(wings[0]);
        List<Kingdom> freed = wings.OrderByDescending(member => (member.capital.city_center - seat.capital.city_center).sqrMagnitude)
            .Take((wings.Count + 1) / 2).ToList();
        List<string> names = freed.Select(member => member.GetKingdomName()).ToList();
        foreach (Kingdom member in freed) CommandAreaSystem.Detach(empire, member);
        return Join(names);
    }

    // 割离治所最远的几座城另置一镇，那边的城主出任节度使。没成返回 null
    private static string Cede(Empire empire, Kingdom lord)
    {
        City capital = lord.capital;
        List<City> towns = lord.cities.Where(city => Usable(city) && city != capital && !(city.GetOrCreate().OccupiedStatus?.Count > 0)).ToList();
        int count = Math.Min(Rules.CedeCities(lord.cities.Count), towns.Count);
        if (capital == null || count <= 0) return null;
        City seat = towns.OrderByDescending(city => (city.city_center - capital.city_center).sqrMagnitude).First();
        List<City> region = towns.OrderBy(city => (city.city_center - seat.city_center).sqrMagnitude).Take(count).ToList();
        PersonView head = KingdomFounding.Leader(seat);
        // 奉诏另置，不算自立
        Kingdom fresh = SecessionGate.Sanctioned(() => KingdomFounding.Available(seat) ? empire.SetEnfeoff(seat, head) : KingdomFounding.Found(seat, head));
        if (fresh == null)
        {
            LogService.LogWarning($"{Tag} {lord.GetKingdomName()} 割{seat.GetCityName()}另置一镇没成");
            return null;
        }
        foreach (City city in region)
            if (city != seat && city.kingdom == lord) city.joinAnotherKingdom(fresh);
        fresh.setCapital(seat);
        fresh.SetFiedTimestamp(World.world.getCurWorldTime());
        empire.join(fresh, true, true);
        fresh.SetRegimeType(RegimeType.LvLing);
        fresh.LoadRegime();
        // 法理：治所所在的那块还没人管的，由新镇代管(见 HegemonCourt.Fiefs)
        fresh.RemoveMainTitle();
        KingdomTitle title = seat.GetTitle();
        if (title?.data != null && title.FindMainTitleKingdom() == null && lord.GetAdministrativeTitle() != title) fresh.SetAdministrativeTitle(title);
        SouthernGarrisonSystem.Convert(fresh);
        SouthernGarrisonSystem.Recolor(empire);
        World.world.zone_calculator?.dirtyAndClear();
        LogService.LogInfo($"{Tag} {lord.GetKingdomName()} 割 {region.Count} 城另置 {fresh.GetKingdomName()}，节度使 {fresh.RulerPerson().Name}");
        return seat.GetCityName();
    }
}
