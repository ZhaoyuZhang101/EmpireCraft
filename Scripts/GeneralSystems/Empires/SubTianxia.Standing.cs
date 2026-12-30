using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 子天下与主天下的关系(用户 2026-12-26 "子天下和天下之间的关系还是有点混乱需要一个逻辑更清晰的玩法"，选五种名分)：
// 任何时候只有一种名分，开战、援救、称号都看它——
//   · 称藩：奉着主天下的共主。与主天下互不开战，遭外敌共主必救，受赐国号，称王不称帝；
//   · 观望：天下无主(或还没去来朝)。自主称王，与主天下互不开战，新共主出现后重新选择；
//   · 不臣：国力过共主一半，或自断朝贡。共主可以问罪，它也可以打主天下；
//   · 外附：成了主天下以外国家的从属。共主可以出兵夺回；列强扶它称帝、断了朝贡，日后才合并(见 Severance)，单是朝贡的照旧称王；脱离外国后退回观望；
//   · 入主："入主就必须使用主天下的任意法理""子天下无法称帝，想在主天下称帝就必须拿主天下的法理""获得中原的法理后会立刻将其设置为主法理""并且迁都"。
//     握有主天下一块王国法理和它的首府就入主：主法理当场换成它、迁都到它的首府、国号跟着它，此后算主天下的一家，
//     照主天下的规矩争天下、称帝(不再有"越南朝""朝鲜朝")；主天下的法理丢光了退回子天下。
// 近代国家不走这一套。
// 亲疏三档(用户 2026-12-26 "有的子天下允许被并入大的天下有的子天下不允许""主要是区分大理和朝鲜的关系")：
//   · 内藩(大理)：算主天下的一块地，统一战争照打、可以并入；自己不问鼎、不称帝；
//   · 外藩(朝鲜、越南)：不并入，不臣的只问罪换藩王；
//   · 远藩(琉球)：不并入，不来朝也不问罪，不派驻官。
// 文化定的写在文化配置 sub_tianxia_tier，按地设的记在帝国法理上(法理台可改)，都城所在的帝国法理设了档的以它为准
public static partial class SubTianxia
{
    public enum Standing { None, Vassal, Aloof, Defiant, Foreign, Entered }

    public const int Inner = 0, Outer = 1, Far = 2;

    public static readonly Standing[] Standings = { Standing.Vassal, Standing.Aloof, Standing.Defiant, Standing.Foreign, Standing.Entered };

    public static int TierOf(Kingdom kingdom)
    {
        EmpireCore seat = SeatCore(kingdom);
        if (MainLeadOf(seat) != null) return Clamp(seat.sub_tianxia_tier);
        return Clamp(CultureService.GetRealmCulture(kingdom).GetSubTianxiaTier());
    }

    private static int Clamp(int tier) => Math.Max(Inner, Math.Min(Far, tier));

    // 可以并入主天下的(内藩)
    public static bool Mergeable(Kingdom kingdom) => Is(kingdom) && TierOf(kingdom) == Inner;

    // 生来的主天下(不管眼下入没入主)
    private static string BirthMain(Kingdom kingdom)
    {
        string main = MainOf(CultureService.GetRealmCulture(kingdom));
        if (main.Length > 0) return main;
        EmpireCore seat = SeatCore(kingdom), lead = MainLeadOf(seat);
        if (lead == null) return "";
        // 本是主天下的朝廷，播迁到了这里，不因此成了藩国；原地被法理台设成子天下的照算
        long from = Core(kingdom).GetOrCreate().sub_tianxia_main_seat;
        return from >= 0 && from != seat.id ? "" : TianxiaSystem.TianxiaId(lead);
    }

    // 每月：主天下的朝廷记下定都的那片法理(见 BirthMain)
    private static void NoteSeat(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || Core(kingdom) != kingdom || Entered(kingdom) || SeatCore(kingdom) is not EmpireCore seat || MainLeadOf(seat) != null) return;
        if (kingdom.GetOrCreate().sub_tianxia_main_seat != seat.id) kingdom.GetOrCreate().sub_tianxia_main_seat = seat.id;
    }

    // 子天下的帝国法理(文化定的朝鲜、越南，或法理台、剧本设的大理)：不作天下之首，不然整个天下的标识都成了它的，共主也认不出来
    // 帝国法理的文化会跟着占住它的朝廷改，按辖下各王国法理原先的文化认：朝鲜占了燕、住成了朝鲜文化，燕还是主天下的
    public static bool Native(EmpireCore core)
    {
        if (core == null) return false;
        if (!string.IsNullOrEmpty(core.sub_tianxia_name)) return true;
        if (MainOf(core.default_culture).Length == 0) return false;
        List<KingdomTitle> titles = EmpireCoreManager.GetTitles(core);
        return titles.Count == 0 || titles.Count(title => MainOf(CultureService.GetInitialTitleCulture(title)).Length > 0) * 2 >= titles.Count;
    }

    // 已入主主天下(立了朝廷的按中央)
    public static bool Entered(Kingdom kingdom)
    {
        Kingdom core = Core(kingdom);
        return core != null && !string.IsNullOrEmpty(core.GetOrCreate().sub_tianxia_entered);
    }

    // 不算进主天下的：外藩、远藩占的城不计数，统一战争不打它
    public static bool Outside(Kingdom kingdom, string tianxia) => Under(kingdom, tianxia) && TierOf(kingdom) != Inner;

    // 主天下眼下的共主(没有为 null)
    public static Kingdom HolderOf(string main)
    {
        if (string.IsNullOrEmpty(main)) return null;
        foreach (EmpireCore core in EmpireCoreManager.EmpireCores.Values)
            if (core != null && core.mandate_kingdom_id >= 0 && core.tianxia_lead_id < 0 && TianxiaSystem.TianxiaId(core) == main &&
                TianxiaSystem.Holder(core) is Kingdom holder) return holder;
        return null;
    }

    public static Standing StandingOf(Kingdom kingdom)
    {
        Kingdom core = Core(kingdom);
        if (core == null || StateModernization.IsModernPower(core)) return Standing.None;
        if (Entered(core)) return Standing.Entered;
        if (!Is(core) || core.IsInEmpire() && !core.IsEmpire()) return Standing.None;
        if (OutsideLord(core) != null) return Standing.Foreign;
        if (Suzerain(core) != null) return Standing.Vassal;
        return core.GetOrCreate().defiant ? Standing.Defiant : Standing.Aloof;
    }

    // 这个主天下的各子天下之国(天下窗口)：城多的在前
    public static List<Kingdom> Of(EmpireCore lead)
    {
        string main = lead == null ? "" : TianxiaSystem.TianxiaId(lead);
        if (main.Length == 0 || World.world?.kingdoms == null) return new List<Kingdom>();
        return World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && Core(kingdom) == kingdom &&
                                                          (kingdom.GetOrCreate().sub_tianxia_entered == main || Under(kingdom, main)))
            .OrderByDescending(kingdom => CityCount(kingdom)).ThenBy(kingdom => kingdom.id).ToList();
    }

    // 连同本国朝廷各道的城
    public static int CityCount(Kingdom kingdom) =>
        kingdom.IsEmpire() ? kingdom.GetEmpire().kingdoms_list.Sum(member => member?.cities?.Count ?? 0) : kingdom.cities?.Count ?? 0;

    // 国力是共主的几成；没有共主为 -1
    public static float PowerShare(Kingdom kingdom)
    {
        Kingdom holder = HolderOf(Entered(kingdom) ? kingdom.GetOrCreate().sub_tianxia_entered : MainOf(kingdom));
        double theirs = holder == null || holder == kingdom ? 0d : WarSituation.Power(holder);
        return theirs <= 0d ? -1f : (float)(WarSituation.Power(kingdom) / theirs);
    }

    public static bool Reaches(Kingdom kingdom, Kingdom holder) => holder?.GetEmpire() is Empire empire && TributaryRelations.InReach(kingdom, empire);

    // ───────── 开战 ─────────

    // 开战闸(见 WarReach.MayDeclare、WarGate.CanDeclare、WarTargetPatch)：称藩、观望的与主天下互不开战；不臣的只由共主问罪，它可以打主天下；
    // 外附的只由共主夺回；内藩照常可以并入。兵权在驻官手里的不得自行开战
    public static bool Bars(Kingdom attacker, Kingdom target)
    {
        if (attacker?.data == null || target?.data == null || attacker == target || attacker.isRekt() || target.isRekt() ||
            attacker.IsInSameEmpire(target)) return false;
        Kingdom from = Core(attacker), to = Core(target);
        if (Commanded(from)) return true;
        Standing ours = StandingOf(from), theirs = StandingOf(to);
        // 子天下之国打主天下
        if (StillSub(ours)) return (ours == Standing.Vassal || ours == Standing.Aloof && TierOf(from) != Inner) && !StillSub(theirs) && InMain(to, MainOf(from));
        // 主天下之国打子天下
        if (!StillSub(theirs) || StateModernization.IsModernPower(from) || !InMain(from, MainOf(to)) || TierOf(to) == Inner) return false;
        return to.GetOrCreate().chastised_by != from.id;
    }

    // 眼下是子天下之国(入了主、近代的不是)
    private static bool StillSub(Standing standing) => standing is not (Standing.None or Standing.Entered);

    private static bool InMain(Kingdom kingdom, string main) => main.Length > 0 && (TianxiaOf(kingdom) == main || HoldsMain(kingdom, main));

    // 每年(见 TianxiaSystem.Tribute)：共主出兵夺回落进外国手里的外藩
    public static void Recover(Kingdom holder, string main)
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            if (kingdom?.data != null && !kingdom.isRekt() && Core(kingdom) == kingdom && Under(kingdom, main) && StandingOf(kingdom) == Standing.Foreign &&
                !kingdom.isInWarWith(holder) && UnityEngine.Random.value < PunishChance && Punish(holder, kingdom)) return;
    }

    // 从外国手里夺回来的：解开原来的上家(见 Reinstate)
    private static void Loosen(Kingdom kingdom)
    {
        if (OutsideLord(kingdom) == null) return;
        if (FeudalVassalService.GetOverlord(kingdom) != null) FeudalVassalService.Break(kingdom);
        if (kingdom.HasTakenAlliance()) kingdom.RemoveTakenAlliance();
        if (PuppetStateSystem.Master(kingdom) != null) PuppetStateSystem.Release(kingdom, null);
        if (ColonySystem.MetropoleOf(kingdom) != null) ColonySystem.Release(kingdom, null);
        Back(kingdom, null);
        Descend(kingdom);
    }

    // 不再是外国的傀儡、又不是近代国家的：去帝号，照旧称王
    private static void Descend(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (!data.sub_tianxia_imperial || StateModernization.IsModernPower(kingdom) || Forcer(kingdom) != null) return;
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        string before = empire?.GetEmpireFullName();
        data.sub_tianxia_imperial = false;
        VassalCourt.Refresh();
        if (empire?.data == null) return;
        empire.data.empire_type_key = "";
        ImperialLegitimacyChallengeService.EndRivalry(empire);
        VassalCourt.Plain(empire);
        EventRecorder.Record(empire, string.Format(LM.Get("throne_lapse_history"), before, empire.GetEmpireFullName()), logKingdom: kingdom);
    }

    // ───────── 帝号 ─────────

    // 子天下的法理都不能作帝号(用户 2026-12-26 "子天下的任何法理都不能作为称帝名称""除非是被强迫称帝的傀儡政权")：不论入了主的还是主天下之国，
    // 手里有几块法理时只从主天下的里取。子天下之国自己(称王的、被迫称帝的)、受外国挟制的、近代国家不限；与主天下的法理重名的不算
    public static bool NameBarred(string name, Kingdom kingdom)
    {
        name = EmpireCoreManager.NormalizeCoreName(name);
        if (string.IsNullOrWhiteSpace(name) || kingdom?.data == null || kingdom.isRekt() || Is(kingdom) || Forcer(kingdom) != null ||
            StateModernization.IsModernPower(kingdom)) return false;
        return NativeNames().Contains(name);
    }

    private static HashSet<string> _names;
    private static float _namesAt;

    internal static void ForgetNames() => _names = null;

    // 子天下各法理的名字，两秒一取
    private static HashSet<string> NativeNames()
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (_names != null && now - _namesAt is >= 0f and < 2f) return _names;
        var native = new HashSet<string>(StringComparer.Ordinal);
        var main = new HashSet<string>(StringComparer.Ordinal);
        void Add(string name, bool sub)
        {
            name = EmpireCoreManager.NormalizeCoreName(name);
            if (!string.IsNullOrWhiteSpace(name)) (sub ? native : main).Add(name);
        }
        foreach (EmpireCore core in EmpireCoreManager.EmpireCores.Values)
        {
            if (core == null || !RealmNamingSystem.IsFormalCore(core)) continue;
            bool sub = MainLeadOf(core) != null;
            // 只剩子天下法理的帝国法理(半岛、交趾)也算子天下的
            List<KingdomTitle> titles = EmpireCoreManager.GetTitles(core);
            Add(core.name, sub || Native(core) || titles.Count > 0 && titles.All(NativeTitle));
            if (sub) Add(core.sub_tianxia_name, true);
        }
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && !title.isRekt()) Add(title.data.name, NativeTitle(title));
        native.ExceptWith(main);
        _names = native;
        _namesAt = now;
        return native;
    }

    private static bool NativeTitle(KingdomTitle title) =>
        MainOf(CultureService.GetInitialTitleCulture(title)).Length > 0 || MainLeadOf(EmpireCoreManager.LawfulCoreOf(title)) != null;

    // ───────── 入主与退回 ─────────

    // 这块王国法理是不是 main 这个主天下的(子天下自己的本土不算)。只认原先的文化：占久了改成自家文化的照样算，不然入了主的反被退回去
    private static bool Central(KingdomTitle title, Kingdom kingdom, string main)
    {
        if (title?.data == null || title.isRekt() || title.title_capital?.data == null || title.title_capital.isRekt() ||
            title.id == kingdom.GetOrCreate().sub_tianxia_home || MainOf(CultureService.GetInitialTitleCulture(title)) == main) return false;
        EmpireCore core = EmpireCoreManager.LawfulCoreOf(title);
        return core != null && MainLeadOf(core) == null && !Native(core) &&
               TianxiaSystem.Lead(core) is EmpireCore lead && TianxiaSystem.TianxiaId(lead) == main;
    }

    // 首府在本国(立了朝廷的连同各道)手里
    private static bool Seated(Kingdom kingdom, KingdomTitle title)
    {
        Kingdom owner = title.title_capital.kingdom;
        return owner == kingdom || owner?.data != null && kingdom.IsEmpire() && owner.GetEmpire() == kingdom.GetEmpire() && owner.cities.Count > 1 &&
               !owner.IsLocalRebelling() && !owner.IsFactionRebelling() && !owner.isInWarWith(kingdom);
    }

    // 名下的、可以不战而取的主天下法理里挑一块：已经在名下的在前，城多的在前
    private static KingdomTitle Pick(Kingdom kingdom, string main)
    {
        HashSet<long> own = null;
        KingdomTitle best = null;
        int bestScore = -1;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title?.title_capital?.data == null || title.title_capital.isRekt() || !Seated(kingdom, title) || !Central(title, kingdom, main)) continue;
            own ??= new HashSet<long>(kingdom.GetRealmTitleIds());
            bool held = own.Contains(title.id);
            // 别国还拿它作主法理的，等打完了再说；停了战就归占住首府的，不让丢了地的原主一直挂着
            if (title.FindMainTitleKingdom() is Kingdom other && other != kingdom && other.isInWarWith(kingdom)) continue;
            int score = (held ? 10000 : 0) + title.getCities().Count(city => city?.kingdom == kingdom);
            if (score <= bestScore) continue;
            best = title;
            bestScore = score;
        }
        return best;
    }

    // 每月(见 Monthly)：拿到主天下的法理就入主，丢光了退回
    private static void Cross(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        bool entered = data.sub_tianxia_entered.Length > 0;
        string main = entered ? data.sub_tianxia_entered : BirthMain(kingdom);
        if (main.Length == 0 || StateModernization.IsModernPower(kingdom) || !kingdom.HasRulerPerson() || !kingdom.hasCapital() ||
            kingdom.IsLocalRebelling() || kingdom.IsFactionRebelling() || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        KingdomTitle current = kingdom.GetMainTitle();
        // 头一块主法理就是本土：安南都护府这类法理原先记作华夏文化的，也不算入主
        if (!entered && data.sub_tianxia_home < 0 && current != null) data.sub_tianxia_home = current.id;
        if (entered)
        {
            // 已经汉化、本就是主天下的人了
            if (MainOf(CultureService.GetRealmCulture(kingdom)).Length == 0 && !data.sub_tianxia_by_land)
            {
                data.sub_tianxia_entered = "";
                return;
            }
            if (current != null && Seated(kingdom, current) && Central(current, kingdom, main)) return;
            if (Pick(kingdom, main) is KingdomTitle next) Adopt(kingdom, next);
            else Retreat(kingdom);
            return;
        }
        // 还受制于外国的先脱身
        if (OutsideLord(kingdom) != null) return;
        if (Pick(kingdom, main) is KingdomTitle title) Enter(kingdom, title, main);
    }

    private static void Enter(Kingdom kingdom, KingdomTitle title, string main)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        string before = Named(kingdom);
        Empire court = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        bool imperial = data.sub_tianxia_imperial;
        data.sub_tianxia_by_land = MainOf(CultureService.GetRealmCulture(kingdom)).Length == 0;
        if (kingdom.HasTakenAlliance()) kingdom.RemoveTakenAlliance();
        data.tianxia_tributary_lead = -1L;
        data.defiant = false;
        data.chastised_by = data.resident_id = -1L;
        data.leave_taken_alliance_preference = 0f;
        data.bestowed_name = data.bound_to = "";
        data.bestowed_clan = -1L;
        data.sub_tianxia_imperial = false;
        data.sub_tianxia_entered = main;
        // 立了朝堂的照诸侯的朝堂：先称王，照主天下的条件再称帝(见 VassalCourt.Proclaim)；原先已称帝的照称
        if (court != null) data.vassal_court = !imperial;
        VassalCourt.Refresh();
        Adopt(kingdom, title);
        EventRecorder.Record(kingdom, string.Format(LM.Get("sub_tianxia_enter_history"), before, title.data.name, title.title_capital.GetCityName()));
        LogService.LogInfo($"[EmpireCraft][子天下] {before} 得 {title.data.name} 法理，入主，迁都 {kingdom.capital?.GetCityName()}");
    }

    // 主天下的法理丢光了：退回子天下，主法理、国号换回本土的
    private static void Retreat(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        Empire court = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        string before = court?.GetEmpireFullName() ?? kingdom.GetKingdomName();
        data.sub_tianxia_entered = "";
        data.sub_tianxia_by_land = data.vassal_court = false;
        kingdom.RemoveMainTitle();
        VassalCourt.Refresh();
        KingdomTitle home = ModClass.KINGDOM_TITLE_MANAGER.get(data.sub_tianxia_home);
        if (home?.title_capital?.data != null && !home.isRekt() && Seated(kingdom, home)) Adopt(kingdom, home);
        else kingdom.ReconcileMainTitle();
        if (court?.data != null)
        {
            // 按地设的，本土也丢了就不再是子天下之国，照诸侯的朝堂称王
            data.vassal_court = !Is(kingdom);
            VassalCourt.Refresh();
            court.data.empire_type_key = "";
            ImperialLegitimacyChallengeService.EndRivalry(court);
            VassalCourt.Plain(court);
        }
        EventRecorder.Record(kingdom, string.Format(LM.Get("sub_tianxia_retreat_history"), before, Named(kingdom)));
    }

    // 换主法理：取到名下、设为主法理、迁都到它的首府、国号跟着它
    private static void Adopt(Kingdom kingdom, KingdomTitle title)
    {
        City seat = title.title_capital;
        if (seat.kingdom != kingdom)
        {
            seat.joinAnotherKingdom(kingdom);
            if (seat.kingdom != kingdom) return;
        }
        if (!kingdom.GetRealmTitleIds().Contains(title.id) || title.FindMainTitleKingdom() is Kingdom former && former != kingdom)
            kingdom.InheritRealmTitles(title.FindRealmTitleHolder(), new[] { title.id });
        Empire court = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        if (court != null)
        {
            // 朝廷改奉这块法理所在的帝国法理；已有别的帝国奉着的，另立一处，不占人家的
            EmpireCore core = EmpireCoreManager.LawfulCoreOf(title);
            Empire bound = core == null || core.empire_id <= 0 || core.empire_id == court.id ? null : ModClass.EMPIRE_MANAGER.get(core.empire_id);
            if (core != null && (bound == null || bound.isRekt() || bound.IsArchived())) EmpireCoreManager.RebindEmpire(court, core);
            else
            {
                court.data.empire_core_id = -1L;
                EmpireCoreManager.newEmpireCore(court, title.data.name);
            }
        }
        // 奉诏定都的锚去掉，下面照主法理迁都(见 KingdomExtension.ReconcileMainTitle)
        kingdom.GetOrCreate().decreed_capital = -1L;
        kingdom.SetMainTitle(title);
        if (court != null)
        {
            if (kingdom.capital != seat) DirectCapital.Settle(kingdom, court, seat);
            RealmNamingSystem.AdoptName(court, title.data.name);
            court.data.empire_type_key = "";
        }
        else kingdom.ReconcileMainTitle();
        AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
    }
}
