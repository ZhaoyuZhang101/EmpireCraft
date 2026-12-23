using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 子天下(用户 2026-12-22 定，朝鲜、越南、琉球用)：文化配置 setting.sub_tianxia 写主天下的标识(华夏写 Huaxia)。只是一项设定，
// 各条规矩接在现成的系统上：
//   · 本文化自成一个天下(彼此照常相争)，又算在主天下的势力范围里：主天下的统一战争、区域霸业不打它，它也不在主天下里问鼎
//     (见 UnificationSystem.Tally、SameRealm)；
//   · 就是藩国，不立帝国(用户 2026-12-23 "不应该有帝国政体""他就是藩国"，以前可以立朝廷只称王)：立帝国的总入口拦着
//     (见 BarsEmpire、EmpireManager.NewEmpire)，君主是国王、继承人是世子，帝国图层上只是一国；旧档里已立的退回王国(见 Demote)。
//     进了近代的(StateModernization.IsModernPower)照常组建政府；旧档里已立帝国又成了主天下以外国家从属的，改称帝国不退；
//   · 国号由主天下的正统王朝赐(用户 2026-12-23 "可以直接用子天下的天下名，但需要向正统中原王国赐予""赐予后就会一直是这个名字，
//     直到被推翻")：向受天命的主天下之国称藩后，赐以天下名(文化配置 sub_tianxia_name，按地设的用法理台上的子天下名)，
//     没得赐之前用自己的国名；换宗主、断朝贡都不改，君主换了别家才收回，新的一家另请(见 Bestow)；
//   · 主动称藩：主天下有共主、天下治世时，够得着的每年 TributeChance 来朝(见 TianxiaSystem.Tribute)，天下动荡时也不散；
//   · 中原王朝不征服它(用户 2026-12-23 "中原王朝一般不会去征服朝鲜等子天下""除非子天下的国家不愿意臣服""但是也只是讨伐然后重新立藩王")：
//     主天下之国平时不对它开战(见 Bars，接在开战总入口)；国力过共主 DefyPower 的不肯来朝，或自己断了朝贡的，记作不臣(见 Defy)，
//     受天命的那一家才可兴师问罪(见 Punish)。战时攻下的城不易主，破了都城或逼其认输就收兵，废旧王、另立一位藩王称藩，不割地(见 Punitive、Reinstate)；
//   · 派官进驻(用户 2026-12-23 "控制力强的时候可以直接派官员进驻子天下掌管兵权""比如袁世凯之于朝鲜")：宗主天下治世、国力过它
//     StationPower 倍、都城在控制范围内时，派一位知兵的朝臣驻扎(见 Station)：藩国不得自行开战、不脱离朝贡，随宗主出征，军队按他的兵略算，
//     遭谁攻打宗主都来救；宗主失势(乱世、国力不到 RecallPower 倍)就召回；
//   · 宗主援救：称藩以后遭本天下以外的国家攻打，宗主正打着别的仗、兵力不如攻方也出兵(见 TributaryRelations.Protect)；
//   · 复国：亡于外敌时君臣投奔宗主，宗主打回旧城就交还复国(借流亡政府，见 ExileGovernmentSystem)。
// 法理台另能按地设(用户 2026-12-22 "法理台里面可以设置嘛""子天下需要能命名""给子天下设置多个帝国法理")：帝国法理记子天下名
// (EmpireCore.sub_tianxia_name)，同一天下里同名的几片连成一个子天下；都城在里面的国不论什么文化都照上面的规矩，主天下是这片所在的天下。
// 文化定的优先(朝鲜文化的国在哪都是华夏的子天下)
public static class SubTianxia
{
    public const float TributeChance = 0.5f;
    // 国力过共主几成的不肯来朝；不臣的每年几成回心转意、几成遭讨伐
    private const double DefyPower = 0.5d;
    private const float RelentChance = 0.1f, PunishChance = 0.3f;
    // 派官进驻、召回要宗主国力是它的几倍；够格的每月几成派
    private const double StationPower = 3d, RecallPower = 2d;
    private const float StationChance = 0.05f;
    // 改称帝国以后的称谓键后缀(LvLing_empire_subtianxia_imperial = 帝国)；没有这个键的照华夏本来的称谓
    public const string ImperialSuffix = "_subtianxia_imperial";
    // 按地设的子天下、本文化没有专属称谓时的称王称谓(LvLing_empire_subtianxia = 国)
    public const string KingSuffix = "_subtianxia";

    // 这个文化从属的主天下标识(不是子天下为空)
    public static string MainOf(string culture) => CultureService.IsValidCulture(culture) ? culture.GetMainTianxiaId() : "";

    public static string MainOf(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return "";
        string main = MainOf(CultureService.GetRealmCulture(kingdom));
        if (main.Length > 0) return main;
        EmpireCore lead = MainLeadOf(SeatCore(kingdom));
        return lead == null ? "" : TianxiaSystem.TianxiaId(lead);
    }

    // 法理台设的子天下：这片帝国法理所在天下之首；没设、自己就是天下之首的为 null
    public static EmpireCore MainLeadOf(EmpireCore core)
    {
        if (core == null || string.IsNullOrEmpty(core.sub_tianxia_name)) return null;
        EmpireCore lead = TianxiaSystem.Lead(core);
        return lead != null && lead != core ? lead : null;
    }

    // 都城所在的帝国法理(临时子核心按它的母核心)
    private static EmpireCore SeatCore(Kingdom kingdom)
    {
        EmpireCore core = kingdom.capital?.GetEmpireCore();
        if (core != null && core.warlord_parent_core_id >= 0 && EmpireCoreManager.Get(core.warlord_parent_core_id) is EmpireCore parent) core = parent;
        return core;
    }

    // 同一天下里与这片同名的子天下各片(含自己)；没设为空
    public static List<EmpireCore> Fellows(EmpireCore core)
    {
        EmpireCore lead = MainLeadOf(core);
        if (lead == null) return new List<EmpireCore>();
        return TianxiaSystem.Members(lead).Where(member => member.sub_tianxia_name == core.sub_tianxia_name).ToList();
    }

    // 这个天下里已有的各个子天下名
    public static List<string> NamesIn(EmpireCore lead) =>
        TianxiaSystem.Members(lead).Where(member => MainLeadOf(member) == lead).Select(member => member.sub_tianxia_name).Distinct().ToList();

    // 法理台改了子天下以后：都城在这片的帝国国号后缀按新身份重取(见 Empire.GetBaseEmpireFullName)
    public static void Restyle(EmpireCore core)
    {
        if (core == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.IsArchived() && empire.CoreKingdom?.capital?.GetEmpireCore() == core)
                empire.data.empire_type_key = "";
    }

    public static bool Is(Kingdom kingdom) => MainOf(kingdom).Length > 0;

    // 这一国是 tianxia 这个主天下的子天下之国
    public static bool Under(Kingdom kingdom, string tianxia) => !string.IsNullOrEmpty(tianxia) && MainOf(kingdom) == tianxia;

    // 两国里有一国是另一国所在天下的子天下之国：统一战争里不算同一个天下(同一个子天下里的照常相争)
    public static bool Apart(Kingdom a, Kingdom b) => (Under(a, TianxiaOf(b)) || Under(b, TianxiaOf(a))) && Circle(a) != Circle(b);

    private static string TianxiaOf(Kingdom kingdom) =>
        kingdom?.data == null || kingdom.isRekt() ? "" : CultureService.GetRealmCulture(kingdom).GetTianxiaId();

    // 不许立帝国：子天下之国是藩国；进了近代的、已改称帝国的不拦。只看这一国自己，不看它眼下在谁的帝国里
    public static bool BarsEmpire(Kingdom kingdom) =>
        Is(kingdom) && !kingdom.GetOrCreate().sub_tianxia_imperial && !StateModernization.IsModernPower(kingdom);

    // 称王：子天下之国(立了朝廷的按中央)，还没改称帝国
    public static bool StyledAsKing(Kingdom kingdom)
    {
        Kingdom core = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        return Is(core) && !core.GetOrCreate().sub_tianxia_imperial;
    }

    // 已改称帝国(称谓照华夏本来的，见 DynastyNaming.CultureVariant)
    public static bool Imperial(Kingdom kingdom)
    {
        Kingdom core = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        return Is(core) && core.GetOrCreate().sub_tianxia_imperial;
    }

    // 子天下的朝廷可以受主天下之国册封、称藩(见 JapanCourt.MaySubmit)
    public static bool MaySubmit(Kingdom court, Empire suzerain)
    {
        Kingdom lord = suzerain?.CoreKingdom;
        return lord?.data != null && court?.data != null && lord != court && court.IsEmpire() && StyledAsKing(court) &&
               Under(court, TianxiaOf(lord));
    }

    // 宗主：这一国称藩的主天下之国(帝国按中央)；不是子天下之国、没称藩、宗主不是主天下的为 null
    public static Kingdom Suzerain(Kingdom kingdom)
    {
        if (!Is(kingdom)) return null;
        Kingdom lord = kingdom.GetTakenAllianceEmpire()?.CoreKingdom;
        return lord?.data != null && !lord.isRekt() && (Under(kingdom, TianxiaOf(lord)) || HoldsMain(lord, MainOf(kingdom))) ? lord : null;
    }

    // 这一国受着 main 这个主天下的天命
    private static bool HoldsMain(Kingdom kingdom, string main) => kingdom != null && !string.IsNullOrEmpty(main) &&
        TianxiaSystem.MandateOf(kingdom) is EmpireCore lead && TianxiaSystem.TianxiaId(lead) == main;

    // 宗主为藩属出兵不论自己忙不忙、打不打得过：攻方是这个子天下以外的国家(子天下里自家相争照常规)，或宗主派了官驻在那里
    public static bool Defends(Kingdom tributary, Kingdom lord, Kingdom attacker) =>
        lord != null && attacker?.data != null && !attacker.isRekt() && Suzerain(tributary) == lord &&
        (Circle(attacker) != Circle(tributary) || Commanded(tributary));

    // 开战闸(见 WarReach.MayDeclare、WarGate.CanDeclare、WarTargetPatch)：主天下之国不打子天下之国，问罪的除外；兵权在驻官手里的不得自行开战
    public static bool Bars(Kingdom attacker, Kingdom target)
    {
        if (attacker?.data == null || target?.data == null || attacker == target || attacker.isRekt() || target.isRekt() ||
            attacker.IsInSameEmpire(target)) return false;
        if (Commanded(attacker)) return true;
        if (!BarsEmpire(target)) return false;
        Kingdom realm = FrontSystem.Realm(attacker);
        return !Is(realm) && !StateModernization.IsModernPower(realm) && target.GetOrCreate().chastised_by != realm.id &&
               (Under(target, TianxiaOf(realm)) || HoldsMain(realm, MainOf(target)));
    }

    // ───────── 不臣与问罪 ─────────

    // 自己断了对主天下的朝贡(见 KingdomExtension.StartToTaken)：记作不臣
    public static void Defy(Kingdom kingdom, Kingdom lord)
    {
        if (!BarsEmpire(kingdom) || kingdom.GetOrCreate().defiant || !HoldsMain(lord, MainOf(kingdom))) return;
        kingdom.GetOrCreate().defiant = true;
        EventRecorder.Record(lord.GetEmpire(), string.Format(LM.Get("sub_tianxia_defiant_history"), kingdom.GetKingdomName(),
            lord.GetKingdomName()), logKingdom: kingdom);
    }

    // 今年肯不肯来朝(见 TianxiaSystem.Tribute)：国力太强的不肯；不臣的多半还不肯，共主可能就此问罪
    public static bool Willing(Kingdom kingdom, Kingdom holder)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        bool strong = WarSituation.Power(kingdom) > WarSituation.Power(holder) * DefyPower;
        if (!data.defiant)
        {
            if (strong) Defy(kingdom, holder);
            return !data.defiant;
        }
        if (!strong && UnityEngine.Random.value < RelentChance)
        {
            data.defiant = false;
            return true;
        }
        if (UnityEngine.Random.value < PunishChance) Punish(holder, kingdom);
        return false;
    }

    // 兴师问罪：打得过、出得起、够得着才发兵，目标定死为另立君主
    public static bool Punish(Kingdom holder, Kingdom kingdom)
    {
        if (!HoldsMain(holder, MainOf(kingdom)) || !BarsEmpire(kingdom) || DiplomacyLaws.WarBlocked || WarSituation.TooBusyForWar(holder) ||
            CorpsSystem.CannotFundWar(holder) || !holder.GetEmpire().CanStartPunitiveWar(kingdom) || !WarReach.Reachable(holder, kingdom)) return false;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        long before = data.chastised_by;
        data.chastised_by = holder.id;
        if (!WarMuster.Declare(holder, kingdom, EmpireWarType.伐不臣, WarGoal.扶立, locked: true, gate: WarMuster.Gate.Law))
        {
            data.chastised_by = before;
            return false;
        }
        EventRecorder.Record(holder.GetEmpire(), string.Format(LM.Get("sub_tianxia_punish_history"), holder.GetKingdomName(),
            kingdom.GetKingdomName()), logKingdom: kingdom);
        return true;
    }

    // 正被主天下的共主问罪
    public static bool Chastised(Kingdom kingdom) => kingdom?.data != null && kingdom.GetOrCreate().chastised_by >= 0;

    // 这一仗是问罪：不走战功结算割地(见 WarSettlement.Applies)
    public static bool Punitive(War war) =>
        war?.data != null && war.GetEmpireWarType() == EmpireWarType.伐不臣 && war.main_attacker?.data != null &&
        war.main_defender?.data != null && war.main_defender.GetOrCreate().chastised_by == war.main_attacker.id;

    // 问罪之师破城不易主(见 CityPatch.FinishedCaptureCore)；破了都城就此收兵、另立藩王
    public static bool Withholds(City city, Kingdom captor)
    {
        Kingdom owner = city?.kingdom;
        if (!Chastised(owner) || captor == null) return false;
        War war = owner.getWars().FirstOrDefault(item => item != null && !item.hasEnded() && Punitive(item) && item.main_defender == owner &&
                                                         item._list_attackers.Contains(captor));
        if (war == null) return false;
        if (city == owner.capital) World.world.wars.endWar(war, WarWinner.Attackers);
        return true;
    }

    // 问罪得胜：新立的藩王(无人可立的仍是旧王)向共主称藩。过几帧再做，不在原版结束战争的同一帧里改关系。返回是不是问罪之仗
    public static bool Reinstate(Kingdom lord, Kingdom kingdom)
    {
        if (lord?.data == null || kingdom?.data == null || kingdom.GetOrCreate().chastised_by != lord.id) return false;
        ColonySystem.Defer(() =>
        {
            if (kingdom.data == null || kingdom.isRekt() || lord.data == null || lord.isRekt() || lord.GetEmpire() is not Empire empire) return;
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            data.defiant = false;
            data.chastised_by = -1L;
            data.leave_taken_alliance_preference = 0f;
            kingdom.JoinTakenAlliance(empire, pForce: true);
            if (kingdom.GetTakenAllianceEmpire() != empire) return;
            if (TianxiaSystem.MandateOf(lord) is EmpireCore lead) data.tianxia_tributary_lead = lead.id;
            EventRecorder.Record(empire, string.Format(LM.Get("sub_tianxia_reseated_history"), lord.GetKingdomName(), kingdom.GetKingdomName(),
                kingdom.RulerPerson().Name), logKingdom: kingdom);
        });
        return true;
    }

    // 称了藩、问罪的仗没打成(作罢、败了、失了天命)的清掉
    private static void Settle(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (data.defiant && Suzerain(kingdom) != null) data.defiant = false;
        if (data.chastised_by < 0) return;
        Kingdom lord = World.world.kingdoms.get(data.chastised_by);
        if (lord?.data == null || lord.isRekt() || !lord.isInWarWith(kingdom) && !WarMuster.Against(lord, kingdom)) data.chastised_by = -1L;
    }

    // ───────── 派官进驻 ─────────

    // 宗主派驻在这里的官(没有为空)
    public static PersonView Resident(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return default;
        long id = kingdom.GetOrCreate().resident_id;
        if (id <= 0 || Suzerain(kingdom) is not Kingdom lord) return default;
        PersonView person = FactionPeople.Of(id);
        return person.Exists && person.Alive && FactionPeople.EmpireOf(person) == lord.GetEmpire() ? person : default;
    }

    // 兵权在宗主派的驻官手里
    public static bool Commanded(Kingdom kingdom) => Resident(kingdom).Alive;

    public static string ResidentTitle(Kingdom kingdom) => string.Format(LM.Get("sub_tianxia_resident_title"), kingdom.GetKingdomName());

    // 这人驻在哪国(人物页的小标)；没有为空
    public static string PostOf(PersonView person)
    {
        if (!person.Alive || person.Id <= 0) return "";
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (kingdom?.data != null && kingdom.GetOrCreate().resident_id == person.Id && Commanded(kingdom)) return ResidentTitle(kingdom);
        return "";
    }

    // 落成、并回换了人物编号的跟到新编号(见 PersonExtras)
    public static void Rekeyed(long before, long now)
    {
        if (before <= 0 || World.world?.kingdoms == null) return;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
            if (kingdom?.data != null && kingdom.GetOrCreate().resident_id == before) kingdom.GetOrCreate().resident_id = now;
    }

    private static void Station(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        Kingdom lord = Suzerain(kingdom);
        bool stationed = data.resident_id > 0;
        if (lord == null && !stationed) return;
        PersonView resident = Resident(kingdom);
        if (stationed && !resident.Alive) data.resident_id = -1L;
        if (lord == null) return;
        bool peace = BarsEmpire(kingdom) && HoldsMain(lord, MainOf(kingdom)) && TianxiaSystem.PhaseOf(lord) == TianxiaSystem.Peace;
        double ours = WarSituation.Power(lord), theirs = WarSituation.Power(kingdom);
        if (resident.Alive)
        {
            if (peace && ours >= theirs * RecallPower)
            {
                March(kingdom, lord);
                return;
            }
            data.resident_id = -1L;
            EventRecorder.Record(lord.GetEmpire(), string.Format(LM.Get("sub_tianxia_recall_history"), lord.GetKingdomName(), resident.Name,
                kingdom.GetKingdomName()), logKingdom: kingdom);
            return;
        }
        if (!peace || ours < theirs * StationPower || UnityEngine.Random.value >= StationChance || kingdom.capital?.data == null ||
            AdministrativeControlSystem.OutOfReach(lord, kingdom.capital)) return;
        // 朝中知兵的一位，已驻别国的不算
        var away = new HashSet<long>(World.world.kingdoms.list.Where(other => other?.data != null).Select(other => other.GetOrCreate().resident_id));
        PersonView pick = EasternPalace.CourtPool(lord.GetEmpire()).Where(person => !away.Contains(person.Id))
            .OrderByDescending(person => person.Stat("warfare")).FirstOrDefault();
        if (!pick.Exists) return;
        data.resident_id = pick.Id;
        FactionPeople.Bio(pick, string.Format(LM.Get("bio_sub_tianxia_resident"), ResidentTitle(kingdom)), default);
        EventRecorder.Record(lord.GetEmpire(), string.Format(LM.Get("sub_tianxia_resident_history"), lord.GetKingdomName(), pick.Name,
            kingdom.GetKingdomName()), logKingdom: kingdom);
    }

    // 驻官带兵随宗主出征：自己没在打仗的才去
    private static void March(Kingdom kingdom, Kingdom lord)
    {
        if (kingdom.hasEnemies() || !lord.hasEnemies()) return;
        foreach (War war in lord.getWars().ToList())
            if (war?.data != null && !war.hasEnded() && !Punitive(war) &&
                !GamePatches.EmpirePeacePatch.HasLeft(kingdom, war, joiningAttackers: war.isAttacker(lord)))
                EmpireCraftKingdomBehCheckPlots.TryJoinWarOnSameSide(war, lord, kingdom);
    }

    // 同属一个圈子：文化定的按文化的天下，按地设的按"主天下+子天下名"，其余按文化的天下
    private static string Circle(Kingdom kingdom)
    {
        if (MainOf(CultureService.GetRealmCulture(kingdom)).Length == 0 && MainLeadOf(SeatCore(kingdom)) is EmpireCore lead)
            return TianxiaSystem.TianxiaId(lead) + "|" + SeatCore(kingdom).sub_tianxia_name;
        return TianxiaOf(kingdom);
    }

    // 王国 AI 每月一查(见 EmpireCraftKingdomBehCheckPlots)：旧档里立了帝国的退回王国，近代的、成了主天下以外国家从属的改称帝国；
    // 没立帝国的看该不该赐国号、收国号
    public static void Monthly(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        if (!kingdom.IsEmpire())
        {
            if (Is(kingdom) || kingdom.GetOrCreate().resident_id > 0)
            {
                Settle(kingdom);
                Station(kingdom);
            }
            Bestow(kingdom);
            return;
        }
        if (!StyledAsKing(kingdom)) return;
        Kingdom outsider = OutsideLord(kingdom);
        Empire empire = kingdom.GetEmpire();
        if (empire?.data == null) return;
        if (outsider == null && !StateModernization.IsModernPower(kingdom))
        {
            // 受着天命的是天下共主(迁都进了按地设的子天下)，不退
            if (TianxiaSystem.MandateOf(kingdom) == null) Demote(empire, kingdom);
            return;
        }
        string before = empire.GetEmpireFullName();
        kingdom.GetOrCreate().sub_tianxia_imperial = true;
        // 国号后缀按帝国重取(见 Empire.GetBaseEmpireFullName)
        empire.data.empire_type_key = "";
        if (Suzerain(kingdom) != null) kingdom.RemoveTakenAlliance();
        string key = outsider != null ? "sub_tianxia_forced_empire_history" : "sub_tianxia_modern_empire_history";
        EventRecorder.Record(empire, string.Format(LM.Get(key), before, empire.GetEmpireFullName(), outsider?.GetKingdomName() ?? ""));
    }

    // 退回王国：各道、封国并回本国(不然帝国一撤各自独立)，羁縻之地、正在起兵的不并；历代君主记作国王，再撤帝国。
    // 按接续撤(continued)：国还在，不算亡国，不进已亡名录
    private static void Demote(Empire empire, Kingdom kingdom)
    {
        try
        {
            foreach (Kingdom member in empire.kingdoms_list.ToList())
            {
                if (member?.data == null || member.isRekt() || member == kingdom || member.GetEmpire() != empire ||
                    member.IsLocalRebelling() || member.IsFactionRebelling() || JimiSystem.IsJimiAdministration(member)) continue;
                foreach (City city in member.cities.ToList())
                    if (city?.data != null && !city.isRekt()) city.joinAnotherKingdom(kingdom);
            }
            foreach (EmpireCraftHistory reign in empire.data.history ?? new List<EmpireCraftHistory>())
                if (reign != null) reign.styled_king = true;
            if (empire.data.currentHistory != null) empire.data.currentHistory.styled_king = true;
            string before = empire.GetEmpireName();
            EmpireManager.HandBackRealmTech(empire);
            ModClass.EMPIRE_MANAGER.dissolveEmpire(empire, continued: true);
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
            LogService.LogInfo($"[EmpireCraft][子天下] {before} 是藩国，不立帝国，退回王国 {kingdom.GetKingdomName()}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][子天下] 退回王国失败: {exception.Message}");
        }
    }

    // 受赐的国号(按界面语言)；没有、在别人帝国里、自己立了帝国的为空
    public static string BestowedName(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return "";
        string name = kingdom.GetOrCreate().bestowed_name;
        return string.IsNullOrEmpty(name) || kingdom.IsInEmpire() || kingdom.IsEmpire() ? "" : WorldMapData.PickParts(name);
    }

    // 赐国号、收国号(见类头)。君主一时空缺不算被推翻
    private static void Bestow(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        bool held = !string.IsNullOrEmpty(data.bestowed_name);
        if (!held && (kingdom.IsInEmpire() || !StyledAsKing(kingdom))) return;
        PersonView ruler = kingdom.RulerPerson();
        SpecificClan house = ruler.Alive ? FactionPeople.ClanOf(ruler) : null;
        if (house == null) return;
        if (held)
        {
            if (house.id == data.bestowed_clan || SpecificClanManager.SameLineage(house, SpecificClanManager.Get(data.bestowed_clan))) return;
            data.bestowed_name = "";
            data.bestowed_clan = -1L;
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
            return;
        }
        Kingdom lord = Suzerain(kingdom);
        if (lord == null || kingdom.HasCustomCountryNaming() || kingdom.IsLocalRebelling() || kingdom.IsFactionRebelling()) return;
        string main = MainOf(kingdom), name = RealmName(kingdom);
        if (name.Length == 0 || !HoldsMain(lord, main)) return;
        // 一个天下名只赐一国
        if (World.world.kingdoms.list.Any(other => other?.data != null && other != kingdom && !other.isRekt() &&
                                                  other.GetOrCreate().bestowed_name == name)) return;
        string before = kingdom.GetKingdomName();
        data.bestowed_name = name;
        data.bestowed_clan = house.id;
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        EventRecorder.Record(lord.GetEmpire(), string.Format(LM.Get("sub_tianxia_bestowed_history"), before, lord.GetKingdomName(),
            WorldMapData.PickParts(name)), logKingdom: kingdom);
    }

    // 这个子天下的天下名("简体|英文|繁体|西语|韩语"，按地设的只有一段)
    private static string RealmName(Kingdom kingdom)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        return MainOf(culture).Length > 0 ? culture.GetSubTianxiaName() : SeatCore(kingdom)?.sub_tianxia_name?.Trim() ?? "";
    }

    // 主天下以外的上家：封建附庸的领主、朝贡的宗主、傀儡的主国、殖民地的宗主国(同一主天下的不算)
    private static Kingdom OutsideLord(Kingdom kingdom)
    {
        Kingdom lord = FeudalVassalService.GetOverlord(kingdom) ?? kingdom.GetTakenAllianceEmpire()?.CoreKingdom ??
                       PuppetStateSystem.Master(kingdom) ?? ColonySystem.MetropoleOf(kingdom);
        if (lord?.data == null || lord.isRekt() || lord == kingdom) return null;
        string main = MainOf(kingdom);
        return TianxiaOf(lord) == main || MainOf(lord) == main ? null : lord;
    }
}
