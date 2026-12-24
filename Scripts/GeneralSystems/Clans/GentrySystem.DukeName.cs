using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世爵的封号(用户 2026-12-24 "为什么封虚法理却不用法理名称""历史上的国公可以用什么名号")：侯、伯用郡望的地名(江陵侯)，
// 国公用国名，取王国法理的名字(鄂国公)。只取法理亲疏里不重要的：同系打头的、地区中心留给宗室封王(用户 2026-12-24)；
// 先取郡望所在的那块，再取与它同系的，再取本朝近处的，再取境外的(遥封)。国名用完了取嘉名(信国公、定国公，HuaxiaDukeStyles.csv)，
// 嘉名也用完才照旧用地名。本朝的国号、世上还在的国、别家已封的、已经封给藩王的都避开。降到侯伯换回地名。
// 只管华夏一线，别处的公爵本来就冠地名。
public static partial class GentrySystem
{
    // 等次变了、每年查承袭时调：封号跟爵级对上。返回 true = 换了封号
    private static bool FitPlace(SpecificClan clan, CompanyRealm realm)
    {
        if (clan?.house?.peerage is not { sage: false, king: false } peerage || !string.IsNullOrEmpty(peerage.style)) return false;
        bool duke = LevelOf(peerage.step) == PeeragesLevel.peerages_3 && LineOf(clan) == "Huaxia";
        if (duke == !string.IsNullOrEmpty(peerage.county)) return false;
        if (!duke)
        {
            peerage.place = peerage.county;
            peerage.county = "";
            return true;
        }
        string state = StateName(clan, realm);
        if (state == null) return false;
        peerage.county = string.IsNullOrEmpty(peerage.place) ? Seat(clan)?.GetCityName() ?? state : peerage.place;
        peerage.place = state;
        return true;
    }

    private static string StateName(SpecificClan clan, CompanyRealm realm)
    {
        City seat = Seat(clan);
        if (realm?.Core == null || seat?.data == null || ModClass.KINGDOM_TITLE_MANAGER == null) return null;
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (SpecificClan other in SpecificClanManager._specificClans)
            if (other != clan && HoldsPeerage(other) && !string.IsNullOrEmpty(other.house.peerage.county)) taken.Add(other.house.peerage.place);
        // 特旨封出去的法理
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && realm.Empire != null && DirectPeerage.Claimant(realm.Empire, title) != null) taken.Add(title.data.name ?? "");
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild) taken.Add(kingdom.GetKingdomName() ?? "");
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.isRekt() && !empire.IsArchived()) taken.Add(empire.GetEmpireName() ?? "");
        // 后楚也避楚
        string dynasty = realm.Empire?.GetEmpireName() ?? realm.Core.GetKingdomName() ?? "";
        bool latin = OverallHelperFunc.IsEnglishLanguage();
        KingdomTitle home = seat.GetTitle();
        var kin = new HashSet<KingdomTitle>(TitleImportanceSystem.Rank(home));
        return ModClass.KINGDOM_TITLE_MANAGER
            .Where(title => title?.data != null && title.title_capital?.data != null && !title.title_capital.isRekt() && (title == home || LineOf(title.title_capital) == "Huaxia"))
            .Select(title => (title, name: title.data.name ?? ""))
            .Where(item => FreeState(item.name, dynasty, taken, latin) && realm.Empire?.GetLegalPeerageHolder(item.title) == null && !Weighty(item.title))
            .OrderBy(item => item.title == home ? 0 : !RealmHolds(realm, item.title.title_capital) ? 3 : kin.Contains(item.title) ? 1 : 2)
            .ThenBy(item => (item.title.title_capital.city_center - seat.city_center).sqrMagnitude)
            .Select(item => item.name).FirstOrDefault() ?? GraceName(dynasty, taken, latin);
    }

    // 嘉名：词库里还空着的随便挑一个
    private static string GraceName(string dynasty, HashSet<string> taken, bool latin)
    {
        string path = global::System.IO.Path.Combine(ModClass._declare?.FolderPath ?? "", "Locales", "Cultures", "Culture_Huaxia", "HuaxiaDukeStyles.csv");
        if (!global::System.IO.File.Exists(path)) return null;
        List<string> free = (OnomasticsHelper.getKeysFromPath(path) ?? new List<string>()).Where(key => !string.IsNullOrWhiteSpace(key) && LM.Has(key))
            .Select(key => LM.Get(key).Trim()).Where(name => FreeState(name, dynasty, taken, latin)).ToList();
        return free.Count == 0 ? null : free[UnityEngine.Random.Range(0, free.Count)];
    }

    // 重要的法理：标了地区中心，或在同系里打头(没有同系的自成一系，也算打头)
    private static bool Weighty(KingdomTitle title) => TitleImportanceSystem.IsCentre(title) || TitleImportanceSystem.Rank(title).FirstOrDefault() == title;

    private static bool RealmHolds(CompanyRealm realm, City city) =>
        realm.IsEmpire ? city.kingdom?.GetEmpire() == realm.Empire : city.kingdom == realm.Kingdom;

    // 这个国名封得出去：没人用、不犯本朝国号；中文只要一两个字的
    public static bool FreeState(string name, string dynasty, ICollection<string> taken, bool latin) =>
        !string.IsNullOrWhiteSpace(name) && (latin || name.Length <= 2) && !taken.Contains(name) && !dynasty.EndsWith(name, StringComparison.Ordinal);
}
