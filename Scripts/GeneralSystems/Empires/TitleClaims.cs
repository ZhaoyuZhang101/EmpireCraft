using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 法理上记的一条宣称：哪一国(之君)，添的还是否的，何时记的
public class TitleClaim
{
    public long kingdom = -1L;
    // 0 = 添加的宣称；1 = 否掉(这国按血缘、旧规矩本来有的宣称不作数)
    public int kind;
    public double since;
}

// 宣称账本(用户 2026-12-12 "把君主的宣称法理和实际法理都在 ui 上体现出来""玩家可以自由添加和修改")。
// 宣称平常是算出来的：西方之国看血缘与旧领地(见 WesternRealm.Claimed)，别的国看握都城、占过半、帝国法理
// (见 WarGoalSystem.ClaimsTitle)。账本记的是手添手否的那几条(存在法理上，KingdomTitleData.claims)：
//   · 添加：这一国对这块法理有宣称，不问血缘、不问占了多少，开战挑目标、战争目标、战后要价都认；
//   · 否掉：这一国对这块法理本来算得出的宣称不作数。
// 国家窗口「法理」页(KingdomOverviewWindow)列两栏：实际法理(Held)与宣称法理(Of)，并在那里增删。
public static class TitleClaims
{
    public const int Added = 0, Denied = 1;

    public class Entry
    {
        public KingdomTitle title;
        // 来由：god 手添、blood 血亲、lost 旧领地、dejure 握都城/占过半；华夏另有 homeland 故土、former 前朝旧疆、clan 宗藩、unity 一统；kin 与起家法理同系
        public string source;
        // 那块地眼下在谁手里(城最多的一家)
        public Kingdom holder;
        // 不在本方手里的城数
        public int cities;
        public bool denied;
        // 旧领地还剩几年(不是旧领地为 -1)
        public float years = -1f;
    }

    public class Holding
    {
        public KingdomTitle title;
        public int ours, total;
        public bool capital;
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    private static TitleClaim Find(KingdomTitle title, Kingdom kingdom, int kind) =>
        title?.data?.claims?.FirstOrDefault(claim => claim.kingdom == kingdom.id && claim.kind == kind);

    // 账本上这一方(一家之主或它的帝国里任何一国)对这块法理有手添的宣称
    public static bool Has(KingdomTitle title, Kingdom realm)
    {
        List<TitleClaim> claims = title?.data?.claims;
        if (claims == null || claims.Count == 0 || !Alive(realm)) return false;
        foreach (TitleClaim claim in claims)
        {
            if (claim.kind != Added) continue;
            if (claim.kingdom == realm.id) return true;
            Kingdom claimant = World.world.kingdoms.get(claim.kingdom);
            if (Alive(claimant) && FrontSystem.Realm(claimant) == FrontSystem.Realm(realm)) return true;
        }
        return false;
    }

    public static bool IsDenied(KingdomTitle title, Kingdom realm)
    {
        List<TitleClaim> claims = title?.data?.claims;
        if (claims == null || claims.Count == 0 || !Alive(realm)) return false;
        foreach (TitleClaim claim in claims)
            if (claim.kind == Denied && claim.kingdom == realm.id) return true;
        return false;
    }

    private static void Set(KingdomTitle title, Kingdom kingdom, int kind, bool on)
    {
        if (title?.data == null || !Alive(kingdom)) return;
        title.data.claims ??= new List<TitleClaim>();
        title.data.claims.RemoveAll(claim => claim.kingdom == kingdom.id && (claim.kind == kind || on));
        if (on) title.data.claims.Add(new TitleClaim { kingdom = kingdom.id, kind = kind, since = World.world.getCurWorldTime() });
        WesternRealm.ClearOpinionCache();
    }

    // 添加宣称(同一国对同一块法理只留一条，添了就不再否)
    public static void Add(KingdomTitle title, Kingdom kingdom) => Set(title, kingdom, Added, true);
    // 否掉：算得出的宣称不作数
    public static void Deny(KingdomTitle title, Kingdom kingdom) => Set(title, kingdom, Denied, true);
    // 撤掉账本上这一国对这块法理记的(添的、否的都撤)，回到照规矩算
    public static void Clear(KingdomTitle title, Kingdom kingdom)
    {
        if (title?.data?.claims == null || kingdom == null) return;
        title.data.claims.RemoveAll(claim => claim.kingdom == kingdom.id);
    }

    // 没了的国留下的记录清掉(每年，见 WesternRealm.Monthly)
    public static void Prune()
    {
        if (ModClass.KINGDOM_TITLE_MANAGER == null) return;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            List<TitleClaim> claims = title?.data?.claims;
            if (claims == null || claims.Count == 0) continue;
            claims.RemoveAll(claim => !Alive(World.world.kingdoms.get(claim.kingdom)));
        }
    }

    // 实际法理：这一方手里有城的各块法理(占得多的在前)
    public static List<Holding> Held(Kingdom kingdom)
    {
        var result = new List<Holding>();
        Kingdom realm = FrontSystem.Realm(kingdom);
        if (realm == null) return result;
        var seen = new Dictionary<long, Holding>();
        City capital = kingdom.capital;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom == null || FrontSystem.Realm(city.kingdom) != realm) continue;
            KingdomTitle title = city.GetTitle();
            if (title == null || title.isRekt()) continue;
            if (!seen.TryGetValue(title.id, out Holding holding))
            {
                holding = new Holding { title = title, total = title.getCities().Count(item => item?.data != null && !item.isRekt()) };
                seen[title.id] = holding;
                result.Add(holding);
            }
            holding.ours++;
            if (city == capital) holding.capital = true;
        }
        return result.OrderByDescending(item => item.capital).ThenByDescending(item => item.ours).ToList();
    }

    // 宣称法理：这一方有宣称、还有城不在手里的各块法理，连同来由；否掉的也列出(denied)，好撤回
    public static List<Entry> Of(Kingdom kingdom)
    {
        var result = new List<Entry>();
        Kingdom realm = FrontSystem.Realm(kingdom);
        if (realm == null || ModClass.KINGDOM_TITLE_MANAGER == null) return result;
        bool western = WesternRealm.Applies(kingdom);
        Kingdom top = western ? WesternRealm.TopOf(kingdom) : realm;
        var kin = new Dictionary<Kingdom, bool>();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title == null || title.isRekt()) continue;
            var outside = new Dictionary<Kingdom, int>();
            int foreign = 0;
            bool blood = false;
            float years = -1f;
            foreach (City city in title.getCities())
            {
                if (city?.data == null || city.isRekt()) continue;
                Kingdom owner = city.kingdom;
                if (owner != null && FrontSystem.Realm(owner) == realm) continue;
                foreign++;
                if (!Alive(owner)) continue;
                outside[owner] = outside.TryGetValue(owner, out int count) ? count + 1 : 1;
                if (!western) continue;
                if (WesternTitles.CountyClaimedBy(city, realm)) years = global::System.Math.Max(years, WesternTitles.ClaimYearsLeft(city));
                if (!kin.TryGetValue(owner, out bool related))
                    kin[owner] = related = WesternRealm.BloodClaim(top, owner);
                blood |= related;
            }
            if (foreign == 0) continue;
            bool added = Find(title, kingdom, Added) != null || Has(title, realm);
            bool denied = IsDenied(title, top) || IsDenied(title, kingdom);
            string source = added ? "god" : western ? blood ? "blood" : years >= 0f ? "lost" : null
                : WarGoalSystem.HoldsTitle(realm, title) ? "dejure" : HuaxiaClaims.Source(realm, title, out years) ??
                  (TitleImportanceSystem.ClaimsKin(realm, title) ? "kin" : null);
            if (source == null) continue;
            result.Add(new Entry
            {
                title = title, source = source, cities = foreign, denied = denied && !added,
                years = source is "lost" or "homeland" or "former" ? years : -1f,
                holder = outside.Count == 0 ? null : outside.OrderByDescending(pair => pair.Value).First().Key
            });
        }
        return result.OrderBy(item => item.denied).ThenByDescending(item => item.cities).ToList();
    }
}
