using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 眼下还有人念着的是哪一朝：遗民复国(PretenderSystem)、民变打前朝旗号(RealmNamingSystem.TryRaiseBanner)共用这一套挑法。
// 用户 2026-12-23 "我怎么没见过有人打前朝的旗号""比如这里的宋"：以前只认最近亡的一朝，宋亡后旧地上称帝一两年的吴、桂把宋顶掉了。
//   · 按分量挑：国祚长短为主，做过天下共主的再加；一样重的取后亡的；
//   · 不按年数作罢，按朝代算(用户"不需要总时限""下个朝代就行""比如反清复明可以打了三百年")：
//     灭了它的那一朝还在，就一直有人念着；之后坐稳过的一朝也亡了才翻篇。坐稳 = 做过天下共主，或在同一块帝国法理上撑满 successor_years 年，
//     割据一两年的不算。
// 数在 LateDynastyRules.json 的 pretender 一节。只在主线程
public static class FormerDynasties
{
    public sealed class Former
    {
        public SpecificClan Clan;
        public EmpireCore Core;
        public string Name;
        // 国祚几年、做没做过天下共主
        public int Reign;
        public bool Sovereign;
        // 亡了几年
        public int Years;
        public float Weight;
    }

    private static LateDynastyRules.PretenderRules Rules => LateDynastyRules.Config.pretender;

    // 国祚算过一回就记着：亡国时间变了(同一族又建过一朝)重算
    private sealed class Tenure { public double Fall; public string Name; public int Years; public bool Sovereign; }
    private static readonly ConditionalWeakTable<SpecificClan, Tenure> Tenures = new();

    private static Tenure TenureOf(SpecificClan clan, string name)
    {
        if (Tenures.TryGetValue(clan, out Tenure known) && known.Fall == clan.empire_fall_timestamp && known.Name == name) return known;
        Tenures.Remove(clan);
        var tenure = new Tenure
        {
            Fall = clan.empire_fall_timestamp, Name = name, Years = ReignYears(clan, name),
            Sovereign = TianxiaSystem.WasSovereign(Array.Empty<long>(), clan)
        };
        Tenures.Add(clan, tenure);
        return tenure;
    }

    // 这一姓以这个国号坐了几年：历代君主在位年数相加。被篡的前朝和后来各姓共用一个帝国，立国、亡国年份分不出是谁的，只能按姓、按号加
    private static int ReignYears(SpecificClan clan, string name)
    {
        string root = clan.GetRootClan()?.name;
        int Sum(IEnumerable<EmpireCraftHistory> pages) => pages?.Where(page => page != null && !page.is_republic &&
                (page.royal_surname == clan.name || !string.IsNullOrEmpty(root) && page.royal_surname == root) &&
                EmpireCoreManager.NormalizeCoreName(string.IsNullOrWhiteSpace(page.dynasty_name) ? page.empire_name : page.dynasty_name) == name)
            .Sum(page => Math.Max(0, page.total_time)) ?? 0;
        int years = 0;
        if (ModClass.ALL_HISTORY_DATA != null)
            foreach (List<EmpireCraftHistory> pages in ModClass.ALL_HISTORY_DATA.Values) years = Math.Max(years, Sum(pages));
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER) years = Math.Max(years, Sum(empire?.data?.history));
        return years;
    }

    // reigning 治下(没有为 null)还念着的前朝里最重的一朝；fits 另加条件(故地在不在境内、属不属这个天下)。没有为 null。
    // nativeOnly：异族入主的前朝不算，也不挤掉它之前的一朝(见 DynastyOrigin)
    public static Former Heaviest(Empire reigning, Func<EmpireCore, bool> fits, bool nativeOnly = false)
    {
        SpecificClan[] clans;
        try { clans = SpecificClanManager._specificClans.ToArray(); }
        catch { return null; }
        var fallen = new List<Former>();
        foreach (SpecificClan clan in clans)
        {
            if (clan == null || clan.empire_fall_timestamp < 0d || !clan.HasHistoryEmpire() || nativeOnly && clan.foreign_house) continue;
            string name = EmpireCoreManager.NormalizeCoreName(clan.empire_name ?? "");
            EmpireCore core = string.IsNullOrWhiteSpace(name) ? null : RealmNamingSystem.AncestralCore(clan);
            if (core == null) continue;
            Tenure tenure = TenureOf(clan, name);
            fallen.Add(new Former
            {
                Clan = clan, Core = core, Name = name, Reign = tenure.Years, Sovereign = tenure.Sovereign,
                Years = Date.getYearsSince(clan.empire_fall_timestamp), Weight = Rules.Weight(tenure.Years, tenure.Sovereign)
            });
        }
        string current = reigning?.GetEmpireName() ?? "";
        Former best = null;
        foreach (Former former in fallen)
        {
            if (best != null && (former.Weight < best.Weight ||
                                 former.Weight == best.Weight && former.Clan.empire_fall_timestamp <= best.Clan.empire_fall_timestamp)) continue;
            if (string.Equals(former.Name, current, StringComparison.Ordinal) || RealmNamingSystem.NameInUse(former.Name, null)) continue;
            if (!fits(former.Core) || fallen.Any(later => Succeeded(former, later))) continue;
            // 血脉还在别处当皇帝的，用不着复
            if (ModClass.EMPIRE_MANAGER.Any(empire => empire?.data != null && !empire.isRekt() && !empire.IsArchived() &&
                                                      SpecificClanManager.SameLineage(empire.EmpireSpecificClan, former.Clan))) continue;
            best = former;
        }
        return best;
    }

    // former 之后的 later 坐稳过、也亡了：念的人改念 later，former 翻篇
    private static bool Succeeded(Former former, Former later) =>
        later != former && !SpecificClanManager.SameLineage(later.Clan, former.Clan) &&
        TianxiaSystem.Lead(later.Core) == TianxiaSystem.Lead(former.Core) &&
        Rules.Succeeds(later.Reign, later.Sovereign, later.Core == former.Core, former.Years - later.Years);

    // 当朝皇族在这座城的人看来是异族：看皇族出身(始祖的文化)，不看朝廷后来改行了谁家的制度——元、清入乡随俗之后，
    // 帝国记的统治文化也跟着改了，认不出来
    public static bool ForeignHouse(Empire empire, City city)
    {
        SpecificClan house = empire?.EmpireSpecificClan;
        if (house == null) return false;
        string origin = SpecificClanManager.getPerson((house.GetRootClan() ?? house).founder)?.culture;
        if (!CultureService.IsValidCulture(origin)) origin = CompositeEmpireService.GetRulingCulture(empire);
        string local = CultureService.GetMainCulture(city, initialize: false);
        return CultureService.IsValidCulture(origin) && CultureService.IsValidCulture(local) && !CultureService.SameKin(origin, local);
    }
}
