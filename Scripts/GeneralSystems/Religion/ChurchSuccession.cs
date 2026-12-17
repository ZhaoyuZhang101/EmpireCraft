using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 教派承统(群友 2026-12-17："教皇没了，新教的教皇只能是天主教的，但是天主教已经灭绝了")。
// 教派没有教廷，要等本宗绝了才自立(见 ReligionSphere"教派与圣地")。以前"绝了"只看本宗这个宗教对象还在不在，而它几乎总在：
// 圣地守本教、从不改宗，本宗总剩一城；真一城不剩了，本土立教又把它在本天下最大的城复兴。可圣地所在之国已奉教派，
// 本宗立不出教宗，教派又轮不上，从此再没有教宗。现在每年(本土立教之前)核一次各普世教会的本宗：
//   · 断绝：没有一国奉它，城也只剩零星(remnant_cities 城以内，或不到最大那支教派的 remnant_share)，连续 lapse_years 年；
//     一城不剩的当年就算；
//   · 承统：同天下的教派里，据着圣地的优先，再是有国家奉的、皇帝兼管的(正教会)靠后，再比信众，最多的一支为本宗：自立教廷、
//     有自己的教宗，不再算脱离罗马(各国照常赴冕、缴什一税、行叙任)；
//   · 圣地不挪：仍是本宗那座城(复兴时挪过的认立教之城)，归奉它的国教宗就在那里，落在异教手里教宗暂驻自己的中心、号召圣战收复
//     (见 PapacySystem.Seats)。旧圣地毁了才另定：自己的中心，再是奉它之国的都城与大城；
//   · 旧本宗的余众并入，其余教派改随它为本宗——一个天下仍只一处圣地、一位教宗。分自哪教照旧记着；
//   · 宗教改革分出的承了统，就不再被本文化施行的宗教改革推着分一遍(见 PapacySystem.ReformedSee)。
// 本宗连对象都没了的教派(旧档)：本天下另有普世教会作正教的改随它，没有的按同一套推出一支承统，免得各支各有教宗。
// 伊斯兰的分支本就自有伊玛目、哈里发座，不在此列。参数在 ReligionTenets.json 的 succession
public static class ChurchSuccession
{
    private sealed class Tally
    {
        public int cities;
        public float people;
        public bool state;
    }

    private static bool Alive(Religion religion) => religion?.data != null && !religion.isRekt();

    public static void YearlyPass()
    {
        if (World.world?.religions == null || World.world.cities == null || ModClass.IS_CLEAR) return;
        ReligionSuccessionConfig config = ReligionTenets.Succession;
        if (!config.enabled) return;
        var branches = new Dictionary<Religion, List<Religion>>();
        var orphans = new Dictionary<string, List<Religion>>();
        foreach (Religion religion in World.world.religions.list)
        {
            if (!Alive(religion) || !ReligionFaith.IsPapal(religion) || ReligionSphere.IsNative(religion)) continue;
            Religion root = ReligionSphere.Root(religion);
            if (root != religion) Group(branches, root, religion);
            else if (!Alive(World.world.religions.get(religion.GetOrCreate().ParentReligionId)))
                Group(orphans, ReligionSphere.SphereOf(religion), religion);
        }
        if (branches.Count == 0 && orphans.Count == 0) return;
        Dictionary<Religion, Tally> tallies = Count();
        foreach (KeyValuePair<Religion, List<Religion>> pair in branches) Review(pair.Key, pair.Value, tallies, config);
        foreach (KeyValuePair<string, List<Religion>> pair in orphans) Settle(null, pair.Key, pair.Value, tallies, config);
    }

    // 本宗一城不剩、也没有国家奉它，同天下有教派能承统：本土立教不把它复兴到别处，等下一年承统
    public static bool HasHeir(Religion root)
    {
        if (!ReligionTenets.Succession.enabled || !ReligionFaith.IsPapal(root)) return false;
        List<Religion> branches = World.world.religions.list.Where(religion => Alive(religion) && religion != root &&
            ReligionFaith.IsPapal(religion) && !ReligionSphere.IsNative(religion) && ReligionSphere.Root(religion) == root).ToList();
        if (branches.Count == 0) return false;
        Dictionary<Religion, Tally> tallies = Count();
        return !Of(tallies, root).state && PickHeir(branches, ReligionSphere.SphereOf(root), tallies, null) != null;
    }

    private static void Group<T>(Dictionary<T, List<Religion>> groups, T key, Religion religion)
    {
        if (key == null) return;
        if (!groups.TryGetValue(key, out List<Religion> list)) groups[key] = list = new List<Religion>();
        list.Add(religion);
    }

    // 各教的城数、信众与有没有国家奉它
    private static Dictionary<Religion, Tally> Count()
    {
        var tallies = new Dictionary<Religion, Tally>();
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || !city.hasReligion()) continue;
            Tally tally = Of(tallies, city.religion);
            tally.cities++;
            tally.people += Mathf.Max(1, city.CountLivingPopulation());
        }
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.hasReligion())
                Of(tallies, kingdom.religion).state = true;
        return tallies;
    }

    private static Tally Of(Dictionary<Religion, Tally> tallies, Religion religion)
    {
        if (!tallies.TryGetValue(religion, out Tally tally)) tallies[religion] = tally = new Tally();
        return tally;
    }

    // 本宗断绝满年限就承统；还有国家奉、或城还多，计年清零
    private static void Review(Religion root, List<Religion> branches, Dictionary<Religion, Tally> tallies, ReligionSuccessionConfig config)
    {
        ReligionExtension.ReligionExtraData data = root.GetOrCreate();
        Tally own = Of(tallies, root);
        Religion heir = PickHeir(branches, ReligionSphere.SphereOf(root), tallies, TrueHolyCity(root, branches));
        if (heir == null || !Dying(own.state, own.cities, Of(tallies, heir), config))
        {
            data.LapsedSince = -1d;
            return;
        }
        if (own.cities > 0)
        {
            double now = World.world.getCurWorldTime();
            if (data.LapsedSince < 0d || now < data.LapsedSince) data.LapsedSince = now;
            if (Date.getYearsSince(data.LapsedSince) < config.lapse_years) return;
        }
        data.LapsedSince = -1d;
        Settle(root, ReligionSphere.SphereOf(root), branches, tallies, config);
    }

    // 还剩几城的，要有国家奉的教派来接；一城不剩的谁都能接
    private static bool Dying(bool state, int cities, Tally heir, ReligionSuccessionConfig config) =>
        !state && (cities == 0 || heir.state && cities <= Mathf.Max(config.remnant_cities, heir.cities * config.remnant_share));

    private static Religion PickHeir(List<Religion> branches, string sphere, Dictionary<Religion, Tally> tallies, City holy) =>
        branches.Where(branch => ReligionSphere.SphereOf(branch) == sphere && Of(tallies, branch).cities > 0)
            .OrderByDescending(branch => holy?.kingdom != null && holy.kingdom.religion == branch)
            .ThenByDescending(branch => Of(tallies, branch).state)
            .ThenBy(branch => branch.GetOrCreate().Caesaropapist)
            .ThenByDescending(branch => Of(tallies, branch).people)
            .ThenBy(branch => branch.data.id).FirstOrDefault();

    // root 为空：本宗连对象都没了
    private static void Settle(Religion root, string sphere, List<Religion> branches, Dictionary<Religion, Tally> tallies,
        ReligionSuccessionConfig config)
    {
        Religion orthodox = ReligionSphere.OrthodoxOf(sphere);
        if (Alive(orthodox) && orthodox != root && ReligionFaith.IsPapal(orthodox))
        {
            Follow(branches, root, orthodox);
            return;
        }
        City oldHoly = TrueHolyCity(root, branches);
        Religion heir = PickHeir(branches, sphere, tallies, oldHoly);
        if (heir == null) return;
        Enthrone(heir, root, branches);
        Follow(branches, root, heir);
        if (Alive(root) && Of(tallies, root).cities > 0) ReligionSphere.Absorb(root, heir);
        City own = heir.GetCity(), seat = oldHoly ?? PickSeat(heir, own);
        if (seat != null) heir.SetCity(seat);
        PapacySystem.AcceptSee(heir);
        ReligionSphere.RefreshNow();
        PapacySystem.SettleExile(heir, own, quiet: true);
        Announce(heir, root, seat);
    }

    private static void Enthrone(Religion heir, Religion root, List<Religion> branches)
    {
        ReligionExtension.ReligionExtraData data = heir.GetOrCreate(), old = root?.GetOrCreate();
        data.SucceededAt = World.world.getCurWorldTime();
        data.SucceededFrom = root?.name ?? "";
        data.RootReligionId = -1L;
        data.LapsedSince = -1d;
        // 东西分过一次的不再分；圣战要收复的城照旧
        data.EasternSplit |= old is { EasternSplit: true } || branches.Any(branch => branch.GetOrCreate().Caesaropapist);
        if (old != null && data.CrusadeCityId < 0) data.CrusadeCityId = old.CrusadeCityId;
    }

    // 各教派改随这一支为本宗(分自哪教照旧记着)
    // 分自别的教派的仍随那一支，不必改
    private static void Follow(List<Religion> branches, Religion lapsed, Religion root)
    {
        foreach (Religion branch in branches)
            if (branch != root && ReligionSphere.BranchParent(branch) == lapsed) branch.GetOrCreate().RootReligionId = root.data.id;
    }

    // 本宗的旧圣地。旧档里断了香火、又被本土立教复兴到最大那座城的，圣地是跟着挪过去的，不认，取立教之城
    // (立教总在各教派分出之前，分出之后还记着一条"立教"就是复兴过)
    private static City TrueHolyCity(Religion root, List<Religion> branches)
    {
        if (root == null) return null;
        City Standing(City city) => city?.data != null && !city.isRekt() ? city : null;
        double split = branches.Select(branch => branch.GetOrCreate().SplitAt).Where(at => at >= 0d).DefaultIfEmpty(double.MaxValue).Min();
        bool revived = ReligionChronicle.Events(root).Any(entry => entry.kind == ReligionChronicle.KindFounding && entry.at > split);
        return (revived ? Standing(World.world.cities.get(root.data.creator_city_id)) : null) ?? Standing(root.GetCity());
    }

    // 旧圣地毁了、不知在哪：自己的中心、奉它之国的都城与大城；城与国都奉它才出得来教宗，都没有就留在中心，连中心也没了取信它的大城
    private static City PickSeat(Religion heir, City own)
    {
        if (Seats(own, heir)) return own;
        List<City> cities = World.world.cities.list.Where(city => city?.data != null && !city.isRekt() && city.religion == heir).ToList();
        return cities.Where(city => Seats(city, heir)).OrderByDescending(city => city.isCapitalCity())
                   .ThenByDescending(city => city.CountLivingPopulation()).FirstOrDefault()
               ?? (own?.data != null && !own.isRekt() ? own : cities.OrderByDescending(city => city.CountLivingPopulation()).FirstOrDefault());
    }

    private static bool Seats(City city, Religion heir) =>
        city?.data != null && !city.isRekt() && city.religion == heir && city.kingdom?.data != null && !city.kingdom.wild &&
        city.kingdom.religion == heir;

    private static void Announce(Religion heir, Religion root, City seat)
    {
        City exile = PapacySystem.ExileCity(heir);
        string place = seat?.GetCityName() ?? LM.Get("label_none");
        string text = root == null ? string.Format(LM.Get("religion_succession_orphan_log"), heir.name, place)
            : exile != null ? string.Format(LM.Get("religion_succession_exile_log"), root.name, heir.name, exile.GetCityName(), place)
            : string.Format(LM.Get("religion_succession_log"), root.name, heir.name, place);
        Kingdom host = (exile ?? seat)?.kingdom;
        TranslateHelper.LogMajor(text, host);
        Empire empire = host?.GetEmpire();
        if (empire?.data != null && !empire.isRekt()) empire.RecordHistory(directContent: text);
        if (root == null) ReligionChronicle.Record(heir, ReligionChronicle.KindPapacy, text);
        else ReligionChronicle.Record(heir, root, ReligionChronicle.KindPapacy, text);
        LogService.LogInfo($"[EmpireCraft][宗教] {text}");
    }
}
