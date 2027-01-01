using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国内行政区按王国法理划界(与国家海外飞地的维护、放弃分开，见 ExclaveMaintenanceSystem)：
//   每座城有自己所属的王国法理；帝国里管这片法理的成员(持有该法理的行政区，或王畿/都城法理所在的中央)
//   才是它该归的行政区。城落在别的行政区或中央名下时，改隶管它法理的那个成员。
//   省由几块法理拼成(见 ProvinceLayoutSystem)：跟本省的城挨着的，法理不同也不动，只理插花地；
//   本区法理里的城(哪怕不连成一片)不动；没有法理的城、帝国里还没有成员管的法理也不动，
//   留待"按法理整合行政区"决议整体重划。首都、王畿等受保护的直辖城、战时代管的城不动。
//   战时只动不在前线的城(见 EnfeoffmentHelper.DeferCity；以前帝国一有战事就整年不做，常年打仗的帝国从不划界)，
//   每个帝国每年最多改隶两座城，免得版图一夜大变。
// 按法理理不到的孤悬城(本省法理里却被隔开、省拼了几块法理后没人管的、平叛收回后散在别省里的；用户 2026-12-20 图上满是单城小圈)：
//   照开局并孤城的规矩(见 ProvinceExclaves)每年另并几片，前线、战时代管、受保护的直辖城不动；并进中央的只并按法理本就归中央的，
//   不然来年又按法理改隶出去，来回倒手。世界地图预设剧本不按法理改隶，孤悬的城照样并。
public static class InternalBoundarySystem
{
    private const int MovesPerYear = 2;
    private static double _lastScan = -1d;

    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            try
            {
                FixOne(empire);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][行政区划界] 检查失败: {exception.Message}");
            }
        }
    }

    // 行政区自己的法理：持有的主法理，或受托管理的法理
    private static KingdomTitle RegionTitle(Kingdom kingdom) =>
        kingdom.GetMainTitle() ?? kingdom.GetAdministrativeTitle();

    private static bool Usable(KingdomTitle title) => title != null && !title.isRekt();

    private static void FixOne(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() ||
            AdministrationReorganizationSystem.IsRunning(empire) || ZhouEraSystem.RoyalReclaimBlocked(empire)) return;
        // 世界地图预设剧本照史实的行政区，不按法理改隶；孤悬的城照样并(开局原样没动过的城不并，见 PreservesAdministration)
        bool byTitle = !WorldMap.WorldMapWilderness.FixedLayout;
        Kingdom core = empire.CoreKingdom;
        if (core == null || core.isRekt()) return;
        bool atWar = empire.HasTerritorialWar();

        // 法理 → 帝国里管它的成员(一个法理隔着长城分设了几个行政区的，几个都记下，见 WorldMap.FrontierWalls)
        var holders = new Dictionary<KingdomTitle, List<Kingdom>>();
        foreach (Kingdom member in empire.kingdoms_list.ToArray())
        {
            if (member == null || member == core || member.isRekt() || !member.IsAdministrativeKingdomType() ||
                member.IsFactionRebelling() || member.IsLocalRebelling()) continue;
            KingdomTitle own = RegionTitle(member);
            if (!Usable(own)) continue;
            if (!holders.TryGetValue(own, out List<Kingdom> list)) holders[own] = list = new List<Kingdom>();
            list.Add(member);
        }
        // 王畿(中央主法理)与都城所在法理归中央直辖
        KingdomTitle coreMain = CompositeEmpireService.DirectMainTitle(empire);
        KingdomTitle coreCapital = core.capital?.GetTitle();
        if (Usable(coreMain)) holders[coreMain] = new List<Kingdom> { core };
        if (Usable(coreCapital)) holders[coreCapital] = new List<Kingdom> { core };

        HashSet<long> protectedCities = empire.GetProtectedDirectCityIds();
        int moves = 0;
        foreach (Kingdom source in byTitle ? empire.kingdoms_list.ToArray() : Array.Empty<Kingdom>())
        {
            if (moves >= MovesPerYear) break;
            if (source == null || source.isRekt() || source.cities == null) continue;
            if (source != core && !source.IsAdministrativeKingdomType()) continue;
            KingdomTitle own = source == core ? null : RegionTitle(source);
            foreach (City city in source.cities.ToArray())
            {
                if (city == null || city.isRekt() || city == source.capital || city == core.capital ||
                    protectedCities.Contains(city.id) || WartimeCustodySystem.InCustody(city) ||
                    WorldMap.WorldMapWilderness.PreservesAdministration(city) ||
                    EnfeoffmentHelper.DeferCity(city, core, atWar)) continue;
                KingdomTitle title = city.GetTitle();
                // 没有法理、或本就在本区法理里(含不连片的飞地)：法理归属没错，不动
                if (!Usable(title) || title == own) continue;
                // 中央名下的王畿/都城法理城也不动
                if (source == core && (title == coreMain || title == coreCapital)) continue;
                // 帝国里还没有成员管这片法理：留待按法理整合行政区时整体重划；管它的行政区治所都隔着长城的也不动
                if (!holders.TryGetValue(title, out List<Kingdom> owners)) continue;
                Kingdom target = owners.FirstOrDefault(owner => owner == core || !WorldMap.FrontierWalls.Separates(city, owner.capital));
                if (target == null || target == source) continue;
                // 省可以跨法理(见 ProvinceLayoutSystem)：省里的城只有成了插花地、四邻没有一座本省的城才改隶
                if (source != core && city.neighbours_cities?.Any(next => next != null && next.kingdom == source) == true) continue;
                city.joinAnotherKingdom(target);
                if (city.kingdom != target) continue;
                FiscalDiagnostics.Count("行政区划界");
                TranslateHelper.LogEventMessage(string.Format(LM.Get("internal_boundary_dejure"),
                    city.GetCityName(), title.data.name, source.GetKingdomName(), target.GetKingdomName()), core);
                if (++moves >= MovesPerYear) break;
            }
        }

        // 并孤悬的城
        bool Rebelling(Kingdom kingdom) => kingdom == null || kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling();
        bool StaysWithCore(City city) => city.GetTitle() is not { } title || !Usable(title) || title == coreMain || title == coreCapital ||
                                         !holders.ContainsKey(title);
        ProvinceExclaves.Fold(empire, protectedCities, ProvinceRules.Config.yearly_folds,
            skip: city => city == core.capital || Rebelling(city.kingdom) || WartimeCustodySystem.InCustody(city) ||
                          WorldMap.WorldMapWilderness.PreservesAdministration(city) || EnfeoffmentHelper.DeferCity(city, core, atWar),
            allow: (part, target) => !Rebelling(target) && (target != core || part.All(StaysWithCore)),
            moved: (from, part, to) =>
            {
                FiscalDiagnostics.Count("行政区划界");
                TranslateHelper.LogEventMessage(string.Format(LM.Get("internal_boundary_enclave"),
                    string.Join(LM.Get("list_separator"), part.Select(city => city.GetCityName())), from.GetKingdomName(), to.GetKingdomName()), core);
            });
    }
}
