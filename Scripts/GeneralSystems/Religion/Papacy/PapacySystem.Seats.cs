using System;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谁据圣地，谁有教宗(用户 2026-12-17："罗马是圣地，教皇只能在圣地，那么无论哪个教派占领了罗马都应该在罗马有教宗；
// 哪怕自立了，罗马被异族占领了，自立的教宗也会发起圣战夺回圣地")。圣地始终是本宗那一座城(见 ReligionSphere"教派与圣地")，
// 教派承统(见 ChurchSuccession)也不挪，只看眼下归谁：
//   · 奉本宗的国占着：教宗是本宗的；
//   · 奉某一教派的国占着：教廷归这一教派，教宗在圣地，有教权、能号召圣战，奉它的帝国不算脱离罗马。本宗这时没有教宗，
//     由最强的一国号召收复。圣城随占着它的教派改宗，换回来再改回去；
//   · 异教占着：本宗没有教宗，等教廷复立；承了统(自立)的教会有流亡教宗，暂驻自己的中心、奉它之国的都城或大城，
//     教权再低、驻地之国在打别的仗也照样号召圣战收复圣地，打不下来隔几年再号召(见 CrusadeReadyAt)，圣地到手就还驻。
// 伊斯兰的分支本就自有伊玛目、哈里发座，不在此列(见 HasSee)
public static partial class PapacySystem
{
    // 本教自己记的那座城(本宗的是圣地，教派、地方教会的只是中心)；荒废的、归野人的不算
    public static City OwnCity(Religion religion)
    {
        City city = religion?.GetCity();
        return city?.data != null && !city.isRekt() && city.kingdom != null && !city.kingdom.wild ? city : null;
    }

    // 据有圣地的教派
    public static bool HoldsHolySite(Religion branch)
    {
        if (branch?.data == null || !ReligionFaith.IsPapal(branch) || !ReligionSphere.IsBranch(branch)) return false;
        Kingdom holder = ReligionSphere.HolySite(branch)?.kingdom;
        return holder?.data != null && !holder.isRekt() && holder.religion == branch;
    }

    // 教宗所在的城：圣地，流亡的取驻地
    public static City SeeCity(Religion religion) => ExileCity(religion) ?? HolyCity(religion);

    // 流亡教廷的驻地；不在流亡的为空
    public static City ExileCity(Religion religion)
    {
        if (!InExile(religion)) return null;
        long id = religion.GetOrCreate().ExileSeeId;
        City city = id >= 0 ? World.world.cities.get(id) : null;
        return city?.data != null && !city.isRekt() && city.kingdom?.data != null && !city.kingdom.isRekt() && !city.kingdom.wild &&
               city.kingdom.religion == religion ? city : null;
    }

    // 承了统的教会，圣地在异教手里(归自家哪一支教派都不算：那一支在圣地自有教宗)
    private static bool InExile(Religion religion)
    {
        if (!Succeeded(religion) || !ReligionFaith.IsPapal(religion) || ReligionSphere.IsLocalChurch(religion)) return false;
        City site = religion.GetCity();
        return site?.data != null && !site.isRekt() && ReligionSphere.Root(site.kingdom?.religion) != religion;
    }

    // 圣地不在本教手里：要收复的那座城(教派占着也算)；在手里的、无主的为空。只论普世教会，伊斯兰的圣地照旧按教权号召
    private static City LostHolySite(Religion religion)
    {
        if (!ReligionFaith.IsPapal(religion)) return null;
        City site = ReligionSphere.HolySite(religion);
        return HolyLandLost(religion, site) ? site : null;
    }

    // 圣战"收复圣地"眼下要打的城：圣地丢了先收复圣地，再轮到本宗另记的那处(见 CrusadeCity)
    private static City HolyWarCity(Religion religion) => LostHolySite(religion) ?? CrusadeCity(religion);

    // 每年(挂在 ReligiousTension 的年度扫描上，教派承统之后)
    public static void SeatsYearly()
    {
        if (World.world?.religions == null || ModClass.IS_CLEAR) return;
        foreach (Religion religion in World.world.religions.list.ToList())
        {
            if (religion?.data == null || religion.isRekt() || !ReligionFaith.IsPapal(religion) || !ReligionSphere.IsNative(religion) ||
                ReligionSphere.IsLocalChurch(religion)) continue;
            try
            {
                NoteOccupant(religion);
                SettleExile(religion);
                // 没有帝国奉它的教会也要号召收复圣地(有帝国奉的在 Yearly 里结算，一年只算一次)
                if (LostHolySite(religion) != null) UpdateReligion(religion);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][教廷] {religion.name} 圣地归属结算失败: {exception.Message}");
            }
        }
    }

    // 圣地易手：圣城随占着它的教派(或本宗)改宗，教廷换了教派就记一笔
    private static void NoteOccupant(Religion root)
    {
        City site = OwnCity(root);
        Religion holder = site?.kingdom?.religion;
        if (holder?.data == null || holder.isRekt() || ReligionSphere.Root(holder) != root) return;
        ReligionExtension.ReligionExtraData data = root.GetOrCreate();
        if (site.religion != holder && ReligionSphere.Root(site.religion) == root) BackgroundReligionSystem.Convert(site, holder, site.religion);
        long seated = holder == root ? -1L : holder.data.id;
        if (data.SeatedBranchId == seated) return;
        data.SeatedBranchId = seated;
        string text = string.Format(LM.Get(holder == root ? "religion_see_restored_log" : "religion_see_taken_log"),
            holder.name, site.GetCityName(), root.name);
        TranslateHelper.LogMajor(text, site.kingdom);
        Empire empire = site.kingdom.GetEmpire();
        if (empire?.data != null && !empire.isRekt()) empire.RecordHistory(directContent: text);
        ReligionChronicle.Record(holder, root, ReligionChronicle.KindPapacy, text);
        LogService.LogInfo($"[EmpireCraft][教廷] {text}");
    }

    // 流亡教廷：圣地落在异教手里就找驻地，收复了还驻。center 是承统时原来的中心；quiet 不出提示(承统的提示里已写明)
    public static void SettleExile(Religion religion, City center = null, bool quiet = false)
    {
        ReligionExtension.ReligionExtraData data = religion.GetOrCreate();
        if (!InExile(religion))
        {
            if (data.ExileSeeId < 0) return;
            string from = World.world.cities.get(data.ExileSeeId)?.GetCityName() ?? "";
            data.ExileSeeId = -1L;
            if (Papacy(religion) is { } papacy) Tell(religion, papacy, "religion_see_returned_log", religion.name, HolyCity(religion).GetCityName(), from);
            return;
        }
        if (ExileCity(religion) != null) return;
        City seat = PickExile(religion, center);
        // 原先的驻地失了另找的，圣地早就不在手里，不说"落入异教之手"
        bool moved = data.ExileSeeId >= 0;
        data.ExileSeeId = seat?.data.id ?? -1L;
        if (seat != null && !quiet)
            Tell(religion, seat.kingdom, moved ? "religion_see_moved_log" : "religion_see_exile_log", religion.name, religion.GetCity().GetCityName(), seat.GetCityName());
    }

    // 驻地：城与国都奉它。原来的中心优先，再取都城、大城；别国有得选就不驻在皇帝自家(教宗不该就是皇帝本人)
    private static City PickExile(Religion religion, City center) =>
        World.world.cities.list.Where(city => city?.data != null && !city.isRekt() && city.religion == religion &&
                                              city.kingdom?.data != null && !city.kingdom.isRekt() && !city.kingdom.wild &&
                                              city.kingdom.religion == religion && city.kingdom.RulerPerson().Alive)
            .OrderBy(city => city.kingdom.IsEmpire()).ThenByDescending(city => city == center)
            .ThenByDescending(city => city.isCapitalCity()).ThenByDescending(city => city.CountLivingPopulation())
            .ThenBy(city => city.data.id).FirstOrDefault();

    private static void Tell(Religion religion, Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogMajor(text, realm);
        ReligionChronicle.Record(religion, ReligionChronicle.KindPapacy, text);
        LogService.LogInfo($"[EmpireCraft][教廷] {text}");
    }
}
