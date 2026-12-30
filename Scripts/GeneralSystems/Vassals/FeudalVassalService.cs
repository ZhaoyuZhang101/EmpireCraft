using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// Direct fealty is separate from both imperial membership and a personal-union alliance.
public static class FeudalVassalService
{
    // 宗主每年加强控制花的名望(以前 300，封君、皇帝年入只有五十到一百，付不起；名望开销按身份年入的新名望重定(用户 2026-11-10 "名望开销也可以调整"；稳态皇帝八九百、一品大员五百上下、封君五百、五品一两百))
    public const int AnnualControlCost = 100;
    public const int ProgressPerLevel = 5;

    private static bool IsFeudal(Kingdom kingdom) => kingdom != null && !kingdom.isRekt() &&
        kingdom.GetRegime()?.type == RegimeType.Feudalism;

    // 废除君主制之后(共和国或现代政体)，任何文化的国家都可以拥有附庸国，不再需要西方封建化制度
    // 只有国家本身(帝国核心王国或独立王国)能收附庸，共和国内部的成员国不能
    public static bool IsPostMonarchy(Kingdom kingdom) => kingdom != null && !kingdom.isRekt() &&
        (!kingdom.IsInEmpire() || kingdom.IsEmpire()) &&
        (kingdom.GetRegime()?.type == RegimeType.Modern || RepublicSystem.IsRepublic(kingdom.GetEmpire()));

    private static bool CanHoldVassals(Kingdom kingdom) => RealmDiplomacySystem.CanChooseOverlord(kingdom) &&
        (IsFeudal(kingdom) || IsPostMonarchy(kingdom));

    public static Kingdom GetOverlord(Kingdom subject)
    {
        if (subject == null || subject.isRekt() || World.world?.kingdoms == null) return null;
        long id = subject.GetOrCreate().feudal_overlord_kingdom_id;
        Kingdom lord = id < 0 ? null : World.world.kingdoms.get(id);
        return lord != subject && lord != null && !lord.isRekt() ? lord : null;
    }

    public static IEnumerable<Kingdom> GetDirectVassals(Kingdom lord)
    {
        if (lord == null || World.world?.kingdoms == null) return Enumerable.Empty<Kingdom>();
        return World.world.kingdoms.Where(candidate => candidate != null && !candidate.isRekt() &&
            candidate.GetOrCreate().feudal_overlord_kingdom_id == lord.id);
    }

    public static bool IsInChain(Kingdom kingdom, Kingdom possibleAncestor)
    {
        var visited = new HashSet<long>();
        for (Kingdom current = kingdom; current != null && visited.Add(current.id); current = GetOverlord(current))
            if (current == possibleAncestor) return true;
        return false;
    }

    private const int MaxDepth = 3;

    // 上面还有几层宗主
    public static int Depth(Kingdom kingdom)
    {
        var visited = new HashSet<long>();
        int depth = 0;
        for (Kingdom current = GetOverlord(kingdom); current != null && visited.Add(current.id); current = GetOverlord(current))
            depth++;
        return depth;
    }

    internal static Kingdom GetFeudalRoot(Kingdom kingdom)
    {
        var visited = new HashSet<long>();
        while (kingdom != null && visited.Add(kingdom.id) && GetOverlord(kingdom) is Kingdom lord)
            kingdom = lord;
        return kingdom;
    }

    public static bool CanBind(Kingdom lord, Kingdom subject)
    {
        if (!CanHoldVassals(lord) || subject == null || subject.isRekt() || lord == subject ||
            !RealmDiplomacySystem.CanChooseOverlord(subject) ||
            AncientWarfareCompatibility.Owns(lord) || AncientWarfareCompatibility.Owns(subject) ||
            (subject.IsEmpire() && subject.GetRegime()?.type != RegimeType.Modern) ||
            SameRuler(subject, lord) ||
            (lord.GetOrCreate().feudal_vassal_level >= 3 && GetOverlord(lord) != null) ||
            // 附庸层级最多三层(宗主 → 附庸 → 陪臣)：陪臣不能再收附庸
            Depth(lord) >= MaxDepth - 1 ||
            // 和平途径不能抢走别人的附庸(征服与上帝工具除外)：附庸不再被邻国排队挖走
            GetOverlord(subject) != null && GetOverlord(subject) != lord ||
            // 不收自己的上家作附庸：封建这条链之外，朝贡、属地、傀儡、帝国中央也算(见 SubjectChain)
            IsInChain(lord, subject) || SubjectChain.Under(lord, subject)) return false;
        // 神力放出的保护期内原宗主收不得(见 MembershipCooldown)；这里是挑对象，不记日志
        if (MembershipCooldown.BlocksVassal(subject, lord, log: false)) return false;
        // 闹翻走了的，二十年内不再和平归附旧主(见 VassalLoyalty)
        if (VassalLoyalty.Estranged(lord, subject)) return false;
        return UsesFeudalVassals(lord) && !TooFar(lord, subject);
    }

    // 封建附庸鞭长莫及(用户 2026-10-27 截图乌拉尔斯克汗国挂着都城在斯德哥尔摩的神圣罗马帝国的附庸："在封建体制下，
    // 离罗马中央很远的附庸应当不成立")：附庸的都城远在宗主(帝国按中央，连同成员)控制范围之外——封臣要亲身效忠、随征、
    // 赴宫廷，隔着大半个大陆这层关系有名无实。行封建附庸的宗主收不得(开战改求赔款、和约不立附庸、和平称臣不受)，
    // 已有的每年结算时一律当场脱离(见 ReleaseDistantVassals；以前每年三成，截图里的乌拉尔斯克要等好几年才走，用户问"这个附庸为什么不解除")。
    // 朝贡体系(远方来朝)不在此列；神力强制附庸不拦。
    // 不接壤也一样(同日截图佛利斯公国是陶瓦夫公国的附庸："这个也是，与宗主国都不接壤")：附庸的地陆上不挨着宗主一系
    // (宗主本国连同所在帝国的成员、同一宗主名下别的附庸；它自己的陪臣不算)，就算路程不远也不成立。跨海的(都城与宗主一系
    // 之首不在同一片陆地)只看路程

    public static bool TooFar(Kingdom lord, Kingdom subject) =>
        UsesFeudalVassals(lord) && subject?.capital != null &&
        (Detached(lord, subject) || AdministrativeControlSystem.OutOfReach(lord, subject.capital));

    // 陆上不挨着宗主一系(见 TooFar)
    public static bool Detached(Kingdom lord, Kingdom subject)
    {
        if (lord?.data == null || subject?.cities == null || subject.cities.Count == 0) return false;
        Kingdom top = EmpireCoreControl.Sovereign(lord) ?? lord;
        if (subject.capital?.getTile() is WorldTile at && top.capital?.getTile() is WorldTile seat && !at.isSameIsland(seat)) return false;
        foreach (City city in subject.cities)
            foreach (TileZone zone in city?.border_zones ?? new HashSet<TileZone>())
                foreach (TileZone next in zone?.neighbours ?? Array.Empty<TileZone>())
                {
                    Kingdom other = next?.city?.kingdom;
                    if (other?.data == null || other == subject || other.isRekt() || IsInChain(other, subject)) continue;
                    if (other == lord || EmpireCoreControl.Sovereign(other) == top) return false;
                }
        return true;
    }

    // 行西方式附庸的：封建化了的文化，或废了君主制的(朝贡体系随之废除，改用附庸国)
    public static bool UsesFeudalVassals(Kingdom lord)
    {
        if (lord?.data == null || lord.isRekt()) return false;
        if (IsPostMonarchy(lord)) return true;
        // 制度照制度文化(旧制犹存的照旧制，见 LegacyInstitutionSystem)
        string culture = CultureService.GetInstitutionCulture(lord);
        return InstitutionSystem.IsEnacted(culture, "western_feudalization");
    }

    // 两国同一位君主(共主)。按人认：纯数据君主(国官职任上者)原版 king 是空的，见 KingdomRulers
    private static bool SameRuler(Kingdom a, Kingdom b)
    {
        if (a == null || b == null) return false;
        // 原版 king 实体直接比(外交判断里调得多，不绕人物视图)
        if (a.king != null || b.king != null) return a.king != null && a.king == b.king;
        if (!KingdomRulers.Active) return false;
        PersonView ruler = a.RulerPerson();
        return ruler.Exists && KingdomRulers.IsRulerOf(ruler, b);
    }

    public static bool Bind(Kingdom lord, Kingdom subject)
    {
        if (!CanBind(lord, subject) || !subject.HasRulerPerson()) return false;
        return BindCore(lord, subject);
    }

    // 强制附庸(上帝工具)：无视外交条件、制度与国力门槛，只保留最基本的安全检查
    public static bool ForceBind(Kingdom lord, Kingdom subject)
    {
        if (lord?.data == null || subject?.data == null || lord.isRekt() || subject.isRekt() || lord == subject ||
            AncientWarfareCompatibility.Owns(lord) || AncientWarfareCompatibility.Owns(subject) ||
            SameRuler(subject, lord) ||
            // 强来的：自己正从属于对方的先翻身(见 SubjectChain.Overturn)，解不开就不立
            !SubjectChain.Overturn(lord, subject) || IsInChain(lord, subject)) return false;
        return BindCore(lord, subject);
    }

    private static bool BindCore(Kingdom lord, Kingdom subject)
    {
        if (GetOverlord(subject) == lord)
        {
            if (subject.HasTakenAlliance())
            {
                subject.RemoveTakenAlliance();
                VassalColorService.Apply(subject, lord);
                SyncColors(subject);
            }
            return true;
        }
        // 世界法则「禁止AI归附」「禁止AI外交(总)」：新立附庸一律在这里兜底(和平归附、战后立附庸、继承、各系统改附庸都经此)；
        // 神力、终端玩家、剧本铺设放行(见 DiplomacyLaws.VassalLawForbids)
        if (DiplomacyLaws.VassalLawForbids(lord, subject)) return false;
        // 神力放出的国保护期内原宗主、原帝国的核心收不得附庸，强制的也不行；打下来的、危急的照旧(见 MembershipCooldown)
        if (MembershipCooldown.BlocksVassal(subject, lord)) return false;
        if (GetOverlord(subject) != null) Break(subject);
        Empire formerEmpire = subject.GetEmpire();
        // 现代正常国家可以作为附庸保留自己的政府；只有原本作为别国成员时才退出旧帝国。
        if (formerEmpire != null && formerEmpire.CoreKingdom != subject) formerEmpire.leave(subject);
        if (subject.HasTakenAlliance()) subject.RemoveTakenAlliance();
        var data = subject.GetOrCreate();
        data.feudal_independent_color_id = subject.data.color_id;
        data.feudal_overlord_kingdom_id = lord.id;
        data.feudal_vassal_level = 1;
        data.feudal_vassal_progress = 0;
        data.feudal_last_control_timestamp = -1d;
        data.feudal_vassal_since = World.world.getCurWorldTime();
        data.feudal_annex_failed_at = -1d;
        VassalLoyalty.Reset(subject);
        if (subject.hasAlliance() && lord.hasAlliance() && subject.getAlliance() == lord.getAlliance())
            subject.getAlliance().leave(subject);
        VassalColorService.Apply(subject, lord);
        SyncColors(subject);
        return true;
    }

    public static void Break(Kingdom subject, bool restoreOriginalColor = true)
    {
        if (subject?.data == null || subject.isRekt()) return;
        var data = subject.GetOrCreate();
        if (data.feudal_overlord_kingdom_id < 0) return;
        Kingdom formerOverlord = GetOverlord(subject);
        ColorAsset formerColor = formerOverlord?.getColor() ?? subject.getColor();
        int independentColorId = data.feudal_independent_color_id;
        data.feudal_overlord_kingdom_id = -1L;
        data.feudal_vassal_level = 0;
        data.feudal_vassal_progress = 0;
        data.feudal_last_control_timestamp = -1d;
        data.feudal_vassal_since = -1d;
        data.feudal_annex_failed_at = -1d;
        VassalColorService.Clear(subject);
        // 旧版把附庸整个染成宗主色的，独立时要换一个颜色；新版附庸本来就是自己的底色，原样保留
        bool legacyRecolored = formerOverlord != null && subject.data.color_id == formerOverlord.data.color_id;
        if (restoreOriginalColor || legacyRecolored)
            KingdomColorService.Restore(subject, restoreOriginalColor ? independentColorId : -1, formerColor,
                useOriginalColor: restoreOriginalColor);
        data.feudal_independent_color_id = -1;
        SyncColors(subject);
        Empire ownEmpire = subject.GetEmpire();
        if (ownEmpire?.CoreKingdom == subject && !ownEmpire.isRekt())
            EmpireCraft.Scripts.GamePatches.EmpireColorPatch.SyncFromCore(ownEmpire);
    }

    public static void Sync(Kingdom subject)
    {
        if (subject?.data == null || subject.isRekt()) return;
        if (subject.GetOrCreate().feudal_overlord_kingdom_id < 0)
        {
            Kingdom suzerain = subject.HasTakenAlliance() ? subject.GetTakenAllianceEmpire()?.CoreKingdom
                : ColonySystem.MetropoleOf(subject) ?? PuppetStateSystem.Master(subject);
            // 傀儡也套宗主色：以前这里只认朝贡、殖民，傀儡的宗主色被月度同步抹掉、两秒后又套上，伪满颜色一直在跳(用户 2026-11-10)
            if (suzerain != null) VassalColorService.Apply(subject, suzerain);
            else VassalColorService.Clear(subject);
            return;
        }
        Kingdom lord = GetOverlord(subject);
        // 帝国收容的同盟军不靠封建制(见 WandererSystem)
        if (!CanHoldVassals(lord) && !WandererSystem.Hosts(lord, subject) ||
            !RealmDiplomacySystem.CanChooseOverlord(subject) ||
            (subject.IsEmpire() && subject.GetRegime()?.type != RegimeType.Modern) ||
            SameRuler(subject, lord) ||
            AncientWarfareCompatibility.Owns(lord) || AncientWarfareCompatibility.Owns(subject) ||
            IsInChain(lord, subject))
        {
            Break(subject);
            if (SameRuler(subject, lord)) PersonalUnionService.OnKingCrowned(subject, subject.RulerPerson());
            return;
        }
        if (subject.HasTakenAlliance()) subject.RemoveTakenAlliance();
        VassalColorService.Apply(subject, lord);
        if (subject.GetOrCreate().feudal_vassal_level >= 3 && subject.hasAlliance())
            subject.getAlliance().leave(subject);
    }

    private static void SyncColors(Kingdom lord)
    {
        SyncColors(lord, new HashSet<long>());
    }

    private static void SyncColors(Kingdom lord, HashSet<long> visited)
    {
        if (lord == null || !visited.Add(lord.id)) return;
        foreach (Kingdom child in GetDirectVassals(lord).ToList())
        {
            VassalColorService.Apply(child, lord);
            SyncColors(child, visited);
        }
    }

    public static Kingdom FindControlTarget(Kingdom lord) => GetDirectVassals(lord)
        .Where(subject => CanIncreaseControl(lord, subject))
        .OrderByDescending(subject => subject.GetNationalPower()).FirstOrDefault();

    public static Kingdom FindAnnexTarget(Kingdom lord) => GetDirectVassals(lord)
        .FirstOrDefault(subject => CanAnnex(lord, subject));

    // 这国眼下肯不肯和平臣服：接壤、好感够、国力不如、没有别的宗主(同 FindPeacefulSubmissionTarget 的条件)
    public static bool WouldSubmit(Kingdom lord, Kingdom subject) =>
        lord?.data != null && subject?.data != null && subject != lord && !subject.isRekt() && subject.HasRulerPerson() &&
        GetOverlord(subject) == null && lord.IsNeighbourWith(subject) &&
        (World.world?.diplomacy?.getOpinion(subject, lord)?.total ?? 0) >= 50 &&
        CanBind(lord, subject) && GetWarPower(lord, false) > GetWarPower(subject, true);

    public static Kingdom FindPeacefulSubmissionTarget(Kingdom lord)
    {
        if (lord == null || World.world?.kingdoms == null) return null;
        // 先用便宜的条件筛(接壤、好感)，好感够的按好感从高到低排(一样的照全世界的先后)，挨个看收不收得(CanBind)，最后才比国力：
        // 国力要把对方一系各国都数一遍(每个都扫一遍全世界的国，一次两三毫秒)，以前好感够的邻国个个都先比国力，大国一次一两百毫秒。
        // 头一个过得了的就是好感最高的，同以前一样。
        // 自己就收不得附庸的(制度不行封建附庸、层级到底)先出局：每问一回好感都整个重算，以前这样的国家也把邻国问个遍
        if (!CanHoldVassals(lord) || !UsesFeudalVassals(lord) || Depth(lord) >= MaxDepth - 1) return null;
        // 邻国先收一遍(以前全世界逐国问"接不接壤"，每问一回把本帝国的城扫一遍)
        HashSet<Kingdom> neighbours = lord.NeighbourRealms();
        if (neighbours.Count == 0) return null;
        var liking = new List<(Kingdom subject, int opinion)>();
        foreach (Kingdom subject in World.world.kingdoms)
        {
            if (subject == null || subject == lord || !neighbours.Contains(subject) || !subject.HasRulerPerson() || GetOverlord(subject) != null) continue;
            int opinion = World.world.diplomacy?.getOpinion(subject, lord)?.total ?? 0;
            if (opinion >= 50) liking.Add((subject, opinion));
        }
        double lordPower = double.NaN;
        foreach ((Kingdom subject, int _) in liking.OrderByDescending(pair => pair.opinion))
        {
            if (!CanBind(lord, subject)) continue;
            if (double.IsNaN(lordPower)) lordPower = GetWarPower(lord, false);
            if (lordPower <= GetWarPower(subject, true)) continue;
            return subject;
        }
        return null;
    }

    public static bool CanJoinAlliance(Kingdom subject, Alliance alliance)
    {
        Kingdom lord = GetOverlord(subject);
        if (lord == null) return true;
        return subject.GetOrCreate().feudal_vassal_level == 1 &&
               (alliance == null || !alliance.kingdoms_hashset.Contains(lord));
    }

    public static bool CanIncreaseControl(Kingdom lord, Kingdom subject)
    {
        PersonView ruler = lord.RulerPerson();
        if (!ruler.Exists || ruler.Renown < AnnualControlCost ||
            GetOverlord(subject) != lord || World.world == null) return false;
        var data = subject.GetOrCreate();
        return data.feudal_vassal_level is >= 1 and <= 3 &&
               (data.feudal_vassal_level < 3 || data.feudal_vassal_progress < ProgressPerLevel) &&
               (data.feudal_last_control_timestamp < 0 ||
                Date.getYearsSince(data.feudal_last_control_timestamp) >= 1);
    }

    public static bool IncreaseControl(Kingdom lord, Kingdom subject)
    {
        if (!CanIncreaseControl(lord, subject)) return false;
        // 花的是君主本人的名望(纯数据君主记在人物表、族谱上，见 PersonView.AddRenown)
        PersonView ruler = lord.RulerPerson();
        if (ruler.Body != null) ruler.Body.editRenown(-AnnualControlCost);
        else ruler.AddRenown(-AnnualControlCost);
        var data = subject.GetOrCreate();
        data.feudal_last_control_timestamp = World.world.getCurWorldTime();
        data.feudal_vassal_progress++;
        if (data.feudal_vassal_progress >= ProgressPerLevel && data.feudal_vassal_level < 3)
        {
            data.feudal_vassal_level++;
            data.feudal_vassal_progress = 0;
            if (data.feudal_vassal_level == 3)
            {
                foreach (Kingdom child in GetDirectVassals(subject).ToList()) Break(child);
                if (subject.hasAlliance()) subject.getAlliance().leave(subject);
            }
        }
        return true;
    }

    // 吞并附庸：控制度练满(三级满进度)照旧可以；此外附庸满六年后——
    //   · 宗主(连同治下各国)实力达到附庸两倍以上；
    //   · 或宗主施行了能容纳多个法理与城市的制度(西方的中央集权君主制等"直辖治理")，实力达到附庸一倍半以上；
    // 双方都没在打仗。吞并是一次尝试，会失败(见 Annex)，失败后十年内不能再试。
    // 三倍 → 两倍：以前附庸收了就几乎吞不掉，王国一层整合不起来(用户 2026-10-21 选"西欧能整合、帝国能倒")
    // 满十年 → 满六年(用户 2026-10-21 选"附庸并入加快")：十年里宗主、附庸只要有一方在打仗就试不成，西欧整合最慢
    private const int AnnexMinYears = 6, AnnexRetryYears = 10;
    private const double AnnexPowerRatio = 2d, CentralizedAnnexPowerRatio = 1.5d;

    // 能容纳多个法理与城市：施行了"直辖治理"特性的制度(西方中央集权君主制、神权国家)
    public static bool HasDirectAdministration(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.IsArchived())
            return InstitutionSystem.HasFeature(empire, InstitutionFeatures.DirectAdministration);
        string culture = CultureService.GetInstitutionCulture(kingdom);
        return !string.IsNullOrEmpty(culture) && InstitutionSystem.HasFeature(culture, InstitutionFeatures.DirectAdministration);
    }

    public static bool CanAnnex(Kingdom lord, Kingdom subject)
    {
        if (!lord.HasRulerPerson() || GetOverlord(subject) != lord || SubTianxia.Unripe(lord, subject) || !WesternRealm.MayTakeRealm(lord, subject) ||
            lord.getWars().Any(war => war != null && !war.hasEnded()) ||
            subject.getWars().Any(war => war != null && !war.hasEnded())) return false;
        var data = subject.GetOrCreate();
        if (data.feudal_vassal_level == 3 && data.feudal_vassal_progress >= ProgressPerLevel) return true;
        if (data.feudal_vassal_since < 0d) data.feudal_vassal_since = World.world.getCurWorldTime();
        if (Date.getYearsSince(data.feudal_vassal_since) < AnnexMinYears) return false;
        if (data.feudal_annex_failed_at >= 0d && Date.getYearsSince(data.feudal_annex_failed_at) < AnnexRetryYears) return false;
        double ratio = GetWarPower(lord, false, subject) / Math.Max(1d, GetWarPower(subject, false));
        return ratio >= (HasDirectAdministration(lord) ? CentralizedAnnexPowerRatio : AnnexPowerRatio);
    }

    // 吞并的成算：控制度越高、实力越悬殊、宗主集权越易成；控制度练满的必成。
    // 基数 0.4 → 0.5(用户 2026-10-21 选"附庸并入加快")：以前一级控制度、实力刚够两倍的只有四成出头，失败了又要等十年
    private const float AnnexChanceBase = 0.5f;

    public static float AnnexChance(Kingdom lord, Kingdom subject)
    {
        var data = subject.GetOrCreate();
        if (data.feudal_vassal_level == 3 && data.feudal_vassal_progress >= ProgressPerLevel) return 1f;
        double ratio = GetWarPower(lord, false, subject) / Math.Max(1d, GetWarPower(subject, false));
        float chance = AnnexChanceBase + 0.12f * (data.feudal_vassal_level - 1) + (float)Math.Min(0.3d, (ratio - 1.5d) * 0.06d);
        if (HasDirectAdministration(lord)) chance += 0.15f;
        return UnityEngine.Mathf.Clamp(chance, 0.2f, 0.9f);
    }

    public static bool Annex(Kingdom lord, Kingdom subject)
    {
        if (!CanAnnex(lord, subject)) return false;
        var data = subject.GetOrCreate();
        // 吞并失败：附庸离心，控制度清零，十年内不能再试；附庸可能就此起兵独立
        if (UnityEngine.Random.value >= AnnexChance(lord, subject))
        {
            data.feudal_annex_failed_at = World.world.getCurWorldTime();
            data.feudal_vassal_progress = 0;
            VassalLoyalty.OnAnnexAttempt(lord, subject, false);
            string failed = string.Format(LM.Get("feudal_annex_failed_history"), lord.GetKingdomName(), subject.GetKingdomName());
            TranslateHelper.LogEventMessage(failed, lord);
            if (UnityEngine.Random.value < 0.35f)
            {
                War war = World.world.diplomacy.startWar(subject, lord, WarTypeLibrary.normal);
                war?.SetEmpireWarType(EmpireWarType.附庸独立);
            }
            return false;
        }
        string subjectName = subject.GetKingdomName();
        VassalLoyalty.OnAnnexAttempt(lord, subject, true);
        WesternRealm.NoteRealmTaken(lord, subject, subject.capital);
        // 宗主能容纳多个法理与城市(集权君主、共和、现代)：附庸真正并入，城市与法理归宗主；否则由宗主兼领(共主)
        if (IsPostMonarchy(lord) || HasDirectAdministration(lord))
        {
            Absorb(lord, subject);
            TranslateHelper.LogEventMessage(string.Format(LM.Get("feudal_annex_absorbed_history"), lord.GetKingdomName(), subjectName), lord);
            return true;
        }
        bool united = UniteUnderLord(lord, subject);
        if (united)
            TranslateHelper.LogEventMessage(string.Format(LM.Get("feudal_annex_union_history"), lord.GetKingdomName(), subjectName), lord);
        return united;
    }

    // 宗主之君本人兼领附庸的君位：纯数据君主这时才落成，挂上名并回(见 KingdomRulerSummon)。返回兼领上了没有
    private static bool CrownLordOver(Kingdom lord, Kingdom subject)
    {
        Actor sovereign = KingdomRulerSummon.Take(lord, null, out bool fresh);
        if (sovereign == null) return false;
        PersonalUnionService.CrownInUnion(subject, sovereign);
        bool united = SameRuler(subject, lord);
        KingdomRulerSummon.Release(sovereign, fresh);
        return united;
    }

    // 共主兼领(未集权的封建宗主)：宗主君主兼任附庸之君，入盟或并入宗主的帝国
    private static bool UniteUnderLord(Kingdom lord, Kingdom subject)
    {
        if (!CrownLordOver(lord, subject)) return false;
        Break(subject);
        subject.updateColor(lord.getColor());
        if (lord.IsInEmpire()) lord.GetEmpire()?.join(subject, pForce: true);
        else PersonalUnionService.JoinAlliance(lord, subject);
        return true;
    }

    // 真正并入：附庸手下的小附庸改向宗主效忠，法理交给宗主君主，城市并入宗主
    private static void Absorb(Kingdom lord, Kingdom subject)
    {
        foreach (Kingdom vassal in GetDirectVassals(subject).ToList())
            if (vassal != lord) BindCore(lord, vassal);
        Empire subjectGovernment = subject.IsEmpire() ? subject.GetEmpire() : null;
        // 法理头衔按人交接(见 TitleHolders)：宗主、附庸之君没有实体也交
        PersonView ruler = lord.RulerPerson();
        Actor former = subject.RulerBody();
        var titles = new List<KingdomTitle>(subject.GetControlledTitles() ?? new List<KingdomTitle>());
        KingdomTitle main = subject.GetMainTitle();
        if (main != null && !titles.Contains(main)) titles.Add(main);
        // 附庸自己组建了政府(现代国家作附庸可保留政府)：政府一解散，其余省州以前就散成一个个独立的小国(现代即"某某自治军")。
        // 和附庸手下的小附庸一样改向宗主效忠；宗主是现代国家的中央时直接编入
        List<Kingdom> governmentMembers = subjectGovernment?.kingdoms_list?
            .Where(member => member != null && member != subject && member != lord && !member.isRekt()).ToList()
            ?? new List<Kingdom>();
        Break(subject);
        if (subjectGovernment != null && !subjectGovernment.IsArchived())
            ModClass.EMPIRE_MANAGER?.dissolveEmpire(subjectGovernment);
        bool joinLordState = lord.IsInEmpire() && IsPostMonarchy(lord);
        if (joinLordState) lord.GetEmpire()?.join(subject, pForce: true);
        else
            foreach (City city in subject.cities?.ToList() ?? new List<City>())
                city.joinAnotherKingdom(lord);
        foreach (Kingdom member in governmentMembers)
        {
            if (member.isRekt() || member.IsInEmpire()) continue;
            if (joinLordState) lord.GetEmpire()?.join(member, pForce: true);
            else BindCore(lord, member);
        }
        if (!ruler.Exists) return;
        foreach (KingdomTitle title in titles)
        {
            if (title == null || title.isRekt()) continue;
            if (former != null && former != ruler.Body) former.GetOwnedTitle()?.Remove(title.id);
            TitleHolders.Grant(ruler, title);
            if (lord.IsTitleWithinRealm(title)) lord.RegisterRealmTitle(title);
        }
    }

    // 旧的吞并实现(兼容)：共和、现代宗主直接并入
    private static bool AnnexLegacy(Kingdom lord, Kingdom subject)
    {
        if (IsPostMonarchy(lord))
        {
            // 共和国/现代国家没有君主可以兼领：附庸直接并入宗主国家
            Empire subjectGovernment = subject.IsEmpire() ? subject.GetEmpire() : null;
            Break(subject);
            if (subjectGovernment != null && !subjectGovernment.IsArchived())
                ModClass.EMPIRE_MANAGER?.dissolveEmpire(subjectGovernment);
            if (lord.IsInEmpire()) lord.GetEmpire()?.join(subject, pForce: true);
            else
                foreach (City city in subject.cities?.ToList() ?? new List<City>())
                    city.joinAnotherKingdom(lord);
            return true;
        }
        if (!CrownLordOver(lord, subject)) return false;
        Break(subject);
        subject.updateColor(lord.getColor());
        if (lord.IsInEmpire()) lord.GetEmpire()?.join(subject, pForce: true);
        else PersonalUnionService.JoinAlliance(lord, subject);
        return true;
    }

    private static void CollectPower(Kingdom kingdom, HashSet<long> visited, Kingdom excluded)
    {
        if (kingdom == null || kingdom.isRekt() ||
            excluded != null && IsInChain(kingdom, excluded) || !visited.Add(kingdom.id)) return;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.IsArchived())
            foreach (Kingdom member in empire.kingdoms_list ?? new List<Kingdom>())
                if (member != kingdom) CollectPower(member, visited, excluded);
        foreach (Kingdom realm in KingdomRulers.RealmsOf(kingdom.RulerPerson()))
            if (realm != kingdom) CollectPower(realm, visited, excluded);
        foreach (Kingdom child in GetDirectVassals(kingdom)) CollectPower(child, visited, excluded);
    }

    private static readonly Dictionary<(long, bool, long), (double power, float at)> WarPowerCache = new();
    private const float WarPowerCacheSeconds = 2f;

    public static double GetWarPower(Kingdom kingdom, bool defending, Kingdom excluded = null)
    {
        if (kingdom == null || kingdom.isRekt()) return 0d;
        var key = (kingdom.id, defending, excluded?.id ?? -1L);
        float now = UnityEngine.Time.unscaledTime;
        if (WarPowerCache.TryGetValue(key, out var cached) && now - cached.at < WarPowerCacheSeconds && now >= cached.at)
            return cached.power;
        if (WarPowerCache.Count > 4000) WarPowerCache.Clear();
        double power = ComputeWarPower(kingdom, defending, excluded);
        WarPowerCache[key] = (power, now);
        return power;
    }

    private static double ComputeWarPower(Kingdom kingdom, bool defending, Kingdom excluded)
    {
        Kingdom root = kingdom;
        if (defending)
        {
            var seen = new HashSet<long>();
            while (GetOverlord(root) is Kingdom lord && seen.Add(root.id)) root = lord;
        }
        var visited = new HashSet<long>();
        CollectPower(root, visited, excluded);
        return visited.Sum(id => World.world.kingdoms.get(id)?.GetNationalPower() ?? 0d);
    }

    // 名分上打不得：自家人、姻亲、上下级、同一君主，或附庸等级不许自行对外开战。不看强弱
    public static bool BarredFromWar(Kingdom attacker, Kingdom target)
    {
        if (attacker == null || target == null || attacker == target || !target.isAlive() ||
            attacker.IsInSameEmpire(target) || RoyalMarriageSystem.Allied(attacker, target) ||
            IsInChain(attacker, target) || IsInChain(target, attacker) || ColonySystem.Bound(attacker, target) ||
            SameRuler(attacker, target) ||
            attacker.hasAlliance() && attacker.getAlliance() == target.getAlliance()) return true;
        Kingdom attackerRoot = GetFeudalRoot(attacker);
        Kingdom targetRoot = GetFeudalRoot(target);
        if (attackerRoot == targetRoot || attackerRoot.IsInSameEmpire(targetRoot)) return true;
        Kingdom lord = GetOverlord(attacker);
        if (lord == null) return false;
        int level = attacker.GetOrCreate().feudal_vassal_level;
        return level >= 3 || level == 2 && (World.world?.diplomacy?.getOpinion(lord, target)?.total ?? 0) >= 0;
    }

    public static bool CanDeclareExternalWar(Kingdom attacker, Kingdom target,
        bool includeImperialMembers = false)
    {
        // 议会王权的国，国库见底时会议不准国王对外开战(见 EstatesSystem)
        if (BarredFromWar(attacker, target) || EstatesSystem.RefusesWar(attacker)) return false;
        bool hostile = (World.world?.diplomacy?.getOpinion(attacker, target)?.total ?? 0) < 0;
        if (!hostile && includeImperialMembers && attacker.IsEmpire())
        {
            Empire empire = attacker.GetEmpire();
            hostile = empire?.kingdoms_list?.Any(member => member != null && !member.isRekt() &&
                member != attacker && member.IsNeighbourWith(target) &&
                (World.world?.diplomacy?.getOpinion(member, target)?.total ?? 0) < 0) == true;
        }
        // 开战的由头：交恶(好感为负)且强过对方整个附庸体系；对那国王位有继承宣称(见 RoyalMarriageSystem)且实力
        // 不太悬殊；或实力是对方整个附庸体系的两倍以上(以强凌弱，好感再好也会动手)
        double ours = GetWarPower(attacker, false), theirs = GetWarPower(target, true);
        // 西方之国开战要宣称(血亲、法理、异教)，没有宣称实力再强也不打；反霸同盟里的国要压过整个同盟(见 WesternRealm)
        bool Enough(double foe) => WesternRealm.Applies(attacker) ? WesternRealm.MayDeclare(attacker, target, ours, foe)
            : hostile ? ours > foe
            : RoyalMarriageSystem.HasClaim(attacker, target) ? ours > foe * 0.8d
            : ours >= foe * 2d;
        if (Enough(theirs)) return true;
        // 对方主力陷在别处、边境空着：把它的国力看低几成再比(见 WarOpening)
        float weakened = WarOpening.Weakened(attacker, target);
        return weakened < 1f && Enough(theirs * weakened);
    }

    public const int DefectorLoyaltyYears = 10;

    // 封建贡赋：附庸每年向直接宗主上贡(陪臣贡给自己的直接宗主，不越级)。
    // 贡额按户数(与朝贡贡金 StartToTaken 同口径)，控制等级越高抽得越重：1/2/3 级 → 户数的 1/6、1/4、1/2；
    // 启用财政时以附庸国库现款为限，付不起就少交(不滚欠账)。国库类目与朝贡同为 Tribute。
    private static double _lastTributeScan = -1d;

    // 名义年贡(不含国库上限)：户数按控制等级抽成，1/2/3 级 → 1/6、1/4、1/2
    public static long YearlyTribute(Kingdom subject)
    {
        if (subject?.data == null) return 0L;
        int households = CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.Households(subject) : subject.units?.Count ?? 0;
        int level = Math.Min(3, Math.Max(1, subject.GetOrCreate().feudal_vassal_level));
        return households / (level == 1 ? 6 : level == 2 ? 4 : 2);
    }

    public static void TryYearlyTribute()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastTributeScan >= 0d && now >= _lastTributeScan && Date.getYearsSince(_lastTributeScan) < 1) return;
        _lastTributeScan = now;
        foreach (Kingdom subject in World.world.kingdoms)
        {
            if (subject?.data == null || subject.isRekt()) continue;
            Kingdom lord = GetOverlord(subject);
            if (lord == null || lord.isRekt() ||
                AncientWarfareCompatibility.Owns(subject) || AncientWarfareCompatibility.Owns(lord)) continue;
            long tribute = YearlyTribute(subject);
            // 离心的少交乃至不交，立了特许约的减半(见 VassalLoyalty)
            tribute = (long)(tribute * VassalLoyalty.TributeFactor(subject));
            if (TreasurySystem.Enabled(subject))
                tribute = Math.Min(tribute, Math.Max(0L, subject.GetTreasuryBalance()));
            if (tribute <= 0L) continue;
            int amount = (int)Math.Min(int.MaxValue, tribute);
            subject.SubMoney(amount, TreasuryCategory.Tribute);
            lord.AddMoney(amount, TreasuryCategory.Tribute);
            FiscalDiagnostics.Count("封建贡赋");
        }
        ReleaseDistantVassals();
        // 西方封建：王权与城主私兵、附庸离心、俘君赎金(见 RoyalPower、VassalLoyalty、RoyalCaptivity)
        RoyalPower.Yearly();
        VassalLoyalty.Yearly();
        RoyalCaptivity.Yearly();
    }

    // 鞭长莫及的封建附庸每年结算时当场脱离(见 TooFar)；神力强制附庸的保护期内不走
    private static void ReleaseDistantVassals()
    {
        foreach (Kingdom subject in World.world.kingdoms.list.ToList())
        {
            if (subject?.data == null || subject.isRekt()) continue;
            Kingdom lord = GetOverlord(subject);
            if (lord == null || lord.isRekt() || AncientWarfareCompatibility.Owns(subject) || AncientWarfareCompatibility.Owns(lord) ||
                MembershipCooldown.ManualJoinActive(subject) || !TooFar(lord, subject)) continue;
            bool detached = Detached(lord, subject);
            Break(subject);
            string text = string.Format(LM.Get(detached ? "feudal_detached_break_history" : "feudal_distant_break_history"),
                subject.GetKingdomName(), lord.GetKingdomName());
            EventRecorder.Record(lord, text);
            EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventOnly(text, lord);
            NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][远方附庸] {subject.GetKingdomName()} " +
                                                     $"{(detached ? "与" + lord.GetKingdomName() + " 一系不接壤" : "远在 " + lord.GetKingdomName() + " 控制范围之外")}，脱离附庸");
        }
    }

    // 军阀时期易帜归附(WarlordEraSystem)：记下时间，此后若干年内不得闹独立
    public static void MarkDefected(Kingdom subject)
    {
        if (subject?.data != null && World.world != null)
            subject.GetOrCreate().feudal_defected_at = World.world.getCurWorldTime();
    }

    public static bool CanSeekIndependence(Kingdom subject)
    {
        Kingdom lord = GetOverlord(subject);
        // 质子在宗主那里，或质子回国即位不久：不求独立(见 HostageSystem)
        if (HostageSystem.Binds(subject)) return false;
        double defectedAt = subject?.data == null ? -1d : subject.GetOrCreate().feudal_defected_at;
        if (defectedAt >= 0d && Date.getYearsSince(defectedAt) < DefectorLoyaltyYears) return false;
        // 去留冷却(见 MembershipCooldown)：神力强制附庸的十五年内、新附的附庸十年内不闹独立
        if (MembershipCooldown.ManualJoinActive(subject)) return false;
        double since = subject?.data == null ? -1d : subject.GetOrCreate().feudal_vassal_since;
        if (since >= 0d && World.world != null && World.world.getCurWorldTime() >= since &&
            Date.getYearsSince(since) < RebellionRules.LocalGraceYears) return false;
        // 开国气象(统一战争期间、统一后三十年)附庸不独立(见 UnificationSystem)
        if (lord != null && UnificationSystem.InGrace(lord)) return false;
        // 行封建制的宗主：看离心，算国力只算宗主本国与忠心的附庸，离心的几家一起算(见 VassalLoyalty)
        if (VassalLoyalty.Governs(lord))
            return subject.HasRulerPerson() && !subject.getWars().Any(war => war != null && !war.hasEnded()) &&
                   VassalLoyalty.RipeForWar(subject, lord);
        return lord != null && subject.HasRulerPerson() &&
               !subject.getWars().Any(war => war != null && !war.hasEnded()) &&
               GetWarPower(subject, false) > GetWarPower(lord, false, subject);
    }

    public static bool StartIndependenceWar(Kingdom subject)
    {
        if (!CanSeekIndependence(subject)) return false;
        return VassalLoyalty.Rise(subject, GetOverlord(subject)) != null;
    }

    public static void ResolveIndependenceWar(War war, WarWinner winner)
    {
        // 殖民地起兵独立(见 ColonySystem)
        ColonySystem.ResolveIndependenceWar(war, winner);
        if (war?.GetEmpireWarType() != EmpireWarType.附庸独立 || winner != WarWinner.Attackers) return;
        Kingdom subject = war.getMainAttacker();
        if (GetOverlord(subject) == war.getMainDefender()) Break(subject);
    }

    public static void ExpandWar(War war)
    {
        if (war == null || war.hasEnded()) return;
        ExpandSide(war, true);
        ExpandSide(war, false);
    }

    private static void ExpandSide(War war, bool attackers)
    {
        var side = attackers ? war._list_attackers : war._list_defenders;
        var opposite = attackers ? war._list_defenders : war._list_attackers;
        var visited = new HashSet<long>();
        var queue = new Queue<Kingdom>(side.Where(kingdom => kingdom != null));
        while (queue.Count > 0)
        {
            Kingdom current = queue.Dequeue();
            if (current == null || current.isRekt() || !visited.Add(current.id)) continue;
            var followers = GetDirectVassals(current).ToList();
            // 殖民地随宗主出征(殖民地自己的独立战争除外，见 ColonySystem)
            if (!ColonySystem.IsIndependenceWar(war)) followers.AddRange(ColonySystem.ColoniesOf(current));
            // 帝国：只有中央自己的仗，听命于中央的成员才随征；成员的仗中央不插手(要求援，见 MemberWarAid)，
            // 有自主外交的诸侯、藩镇看好感自己决定(见 CheckJoinWar)；战国周室不再号令诸侯。
            // 封建帝国别国打上门、中央是主守方时，诸侯也随征(用户 2026-10-21 选"称帝后动员不变差"，见 EmpirePeacePatch.FollowsIntoWar)
            Empire empire = current.GetEmpire();
            if (empire != null && current == empire.CoreKingdom && war.getMainAttacker() != null &&
                war.getMainDefender() != null && !war.getMainAttacker().IsInSameEmpire(war.getMainDefender()) &&
                !MemberWarAid.IsMemberWar(war, empire, attackers) && ZhouEraSystem.Era(empire) < ZhouEraSystem.Warring)
                followers.AddRange(empire.kingdoms_list.Where(member => member != null && member != current &&
                    EmpirePeacePatch.FollowsIntoWar(empire, member, war) && !EmpirePeacePatch.HasLeft(member, war, attackers)));
            bool directIndependence = GetOverlord(war.getMainAttacker()) == war.getMainDefender() ||
                                      ColonySystem.IsIndependenceWar(war);
            if (!attackers && !directIndependence && GetOverlord(current) is Kingdom protector)
                followers.Add(protector);
            // 宗主保护殖民地
            if (!attackers && !directIndependence && ColonySystem.MetropoleOf(current) is Kingdom metropole)
                followers.Add(metropole);
            followers.AddRange(KingdomRulers.RealmsOf(current.RulerPerson()));
            foreach (Kingdom follower in followers)
            {
                if (follower == null || follower.isRekt() || opposite.Contains(follower)) continue;
                // 离心的附庸不应征(见 VassalLoyalty.SitsOut)
                if (!side.Contains(follower) && VassalLoyalty.SitsOut(war, current, follower, attackers)) continue;
                if (!side.Contains(follower))
                {
                    if (attackers) war.joinAttackers(follower);
                    else war.joinDefenders(follower);
                }
                queue.Enqueue(follower);
            }
        }
    }
}
