using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

public enum InvestitureMode
{
    Granted,        // 册封继承：帝国说了算，嗣君受天子册封
    Petition,       // 请封继承：封国自定嗣君，报天子承认
    SelfProclaimed  // 自立继承：封国直接立君，天子只能追认或兴兵
}

// 诸侯(藩王)继承时的册封判定。
//
// 每次藩王去世、出现继承时现场比较两个 0~100 的分数：
//   宗主权威 A = 天命 35% + 尊王派中央占比 25% + 核心王国/封国实力比 25% + 已施行集权制度 15%
//   封国自主 S = 诸侯派中央占比 30% + 封国占帝国的体量 30% + 受封年数 20% + 对帝国的疏离 20%
// 差值 S-A 决定继承方式；施行「诸侯世守」前诸侯最多只能请封，施行后才可能自立。
// 继承人只有嫡系世袭一种(就是封国自己的继承人)，"自择"指的是由封国而不是帝国来定人选。
//
// 两种封国走同一套判定：
//   · 分封制/封建制的实封附庸国 —— 由 EmpireCraftKingdomBehCheckKing 在附庸国即位时调用；
//   · 律令制的虚封王爵 —— 由 Empire.ProcessLegalPeerageSuccession 在支系承袭时调用，没有军队，不会打仗。
public static class VassalInvestitureService
{
    private const float EscalationGap = 20f;
    private const int DefianceWarYears = 5;
    private const int DefianceVictoryYears = 30;
    private const float DefianceVictoryAutonomyBonus = 15f;

    // 附庸自行继承由制度特性 vassal_self_succession 提供，任何线的节点都可以声明
    public static bool IsSelfSuccessionEnacted(Empire empire) =>
        empire != null && InstitutionSystem.HasFeature(empire, InstitutionFeatures.VassalSelfSuccession);

    public static InvestitureMode Evaluate(float authority, float autonomy, bool selfSuccession)
    {
        float gap = autonomy - authority;
        if (gap <= 0f) return InvestitureMode.Granted;
        if (selfSuccession) return gap > EscalationGap ? InvestitureMode.SelfProclaimed : InvestitureMode.Petition;
        return gap > EscalationGap ? InvestitureMode.Petition : InvestitureMode.Granted;
    }

    #region 分数

    private static float GetSuzerainAuthority(Empire empire, float coreStrengthShare)
    {
        // 已施行的集权制度给宗主权威的加成：制度特性 vassal_authority 的最高值(0~100)
        float centralization = Mathf.Clamp(InstitutionSystem.GetFeature(empire, InstitutionFeatures.VassalAuthority),
            0f, 100f);
        float score = Mathf.Clamp(empire.Mandate, 0, 100) * 0.35f +
                      GetFactionShare(empire, FactionType.尊王, FactionType.中央) * 0.25f +
                      Mathf.Clamp(coreStrengthShare, 0f, 100f) * 0.25f +
                      centralization * 0.15f;
        return Mathf.Clamp(score, 0f, 100f);
    }

    private static float GetVassalAutonomy(Empire empire, float sizeShare, float tenureScore, float estrangement,
        float bonus)
    {
        float score = GetFactionShare(empire, FactionType.诸侯, FactionType.自治) * 0.30f +
                      Mathf.Clamp(sizeShare, 0f, 100f) * 0.30f +
                      Mathf.Clamp(tenureScore, 0f, 100f) * 0.20f +
                      Mathf.Clamp(estrangement, 0f, 100f) * 0.20f +
                      bonus;
        return Mathf.Clamp(score, 0f, 100f);
    }

    // 同一立场在不同政体下叫法不同(华夏"尊王/诸侯"、西方"中央/自治")，取其中最强的一支
    private static float GetFactionShare(Empire empire, params FactionType[] types)
    {
        return empire.CoreKingdom?.GetRegime()?.GetPlayerFactions()
                   ?.Where(faction => faction != null && !faction.Ban && types.Contains(faction.Type))
                   .Select(faction => (float)faction.CentralRatio).DefaultIfEmpty(0f).Max()
               ?? 0f;
    }

    private static FixedFaction GetVassalFaction(Empire empire) => StrongestFaction(empire, FactionType.诸侯, FactionType.自治);

    private static FixedFaction StrongestFaction(Empire empire, params FactionType[] types)
    {
        return empire.CoreKingdom?.GetRegime()?.GetPlayerFactions()
            ?.Where(faction => faction != null && !faction.Ban && types.Contains(faction.Type))
            .OrderByDescending(faction => faction.CentralRatio).FirstOrDefault();
    }

    // 有效兵力：只看这个王国自己的在编士兵。帝国直辖的战争不会调动下辖行政区，没钱招不到新兵，
    // 正统(天命)低落还会拖累战斗力，所以核心王国再大也可能一个能打的兵都没有。
    private static float GetMilitaryStrength(Kingdom kingdom, Empire empireOfCore = null)
    {
        if (kingdom == null || kingdom.isRekt()) return 0f;
        // 按军团实额算：原版口径的兵数是折过的，小国都折成一两个兵，比不出强弱(2026-12-12)；没有军团的才用它
        float strength = CorpsSystem.Of(kingdom).Sum(corps => corps.strength);
        if (strength <= 0f) strength = Math.Max(0, kingdom.countTotalWarriors());
        if (kingdom.GetMoney() <= 0) strength *= 0.7f;
        if (empireOfCore != null) strength *= 0.5f + 0.5f * Mathf.Clamp(empireOfCore.Mandate, 0, 100) / 100f;
        return strength;
    }

    private static void EvaluateKingdom(Empire empire, Kingdom vassal, out float authority, out float autonomy)
    {
        float coreStrength = GetMilitaryStrength(empire.CoreKingdom, empire);
        float vassalStrength = GetMilitaryStrength(vassal);
        float coreShare = coreStrength + vassalStrength <= 0f
            ? 50f
            : 100f * coreStrength / (coreStrength + vassalStrength);

        int empireCities = empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt())
            .Sum(kingdom => kingdom.countCities());
        float sizeShare = empireCities <= 0 ? 0f : 100f * vassal.countCities() / empireCities;

        double fiefTimestamp = vassal.GetFiedTimestamp();
        float tenure = fiefTimestamp < 0 ? 0f : Date.getYearsSince(fiefTimestamp) * 2f;

        int opinion = World.world?.diplomacy?.getOpinion(vassal, empire.CoreKingdom)?.total ?? 0;
        float estrangement = 50f - opinion * 0.5f;

        double victory = vassal.GetOrCreate().investiture_defiance_victory_timestamp;
        float bonus = victory >= 0 && Date.getYearsSince(victory) < DefianceVictoryYears
            ? DefianceVictoryAutonomyBonus
            : 0f;

        authority = GetSuzerainAuthority(empire, coreShare);
        autonomy = GetVassalAutonomy(empire, sizeShare, tenure, estrangement, bonus);
    }

    #endregion

    #region 实封附庸国

    // 附庸国的嗣君刚刚即位(已经是国王)时调用。
    public static void OnVassalSuccession(Kingdom vassal, Actor heir)
    {
        if (vassal == null || vassal.isRekt() || vassal.IsEmpire() || !vassal.IsInEmpire()) return;
        if (vassal.IsLocalRebelling() || vassal.IsFactionRebelling()) return;
        Empire empire = vassal.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null ||
            empire.CoreKingdom.isRekt() || empire.CoreKingdom == vassal) return;
        if (heir == null || heir.isRekt() || !heir.isAlive() || !KingdomRulers.IsRulerOf(PersonView.Of(heir), vassal)) return;

        // 生前受过册的世子：名分早定，直接受册，不再议(王室管不了诸侯的时候这份册封不作数)
        if (FiefHeirSystem.Redeem(vassal, heir) && !ZhouEraSystem.RoyalReclaimBlocked(empire))
        {
            Record(empire, vassal, heir, "investiture_invested_heir_history", heir.getName(), vassal.GetKingdomName());
            return;
        }
        EvaluateKingdom(empire, vassal, out float authority, out float autonomy);
        InvestitureMode mode = Evaluate(authority, autonomy, IsSelfSuccessionEnacted(empire));
        // 周制春秋战国王室衰微：诸侯自立嗣君，天子不再册封或驳回改立，只能追认(春秋时实力足够才可能兴兵)
        if (ZhouEraSystem.RoyalReclaimBlocked(empire)) mode = InvestitureMode.SelfProclaimed;
        string vassalName = vassal.GetKingdomName();
        switch (mode)
        {
            case InvestitureMode.Granted:
                Record(empire, vassal, heir, "investiture_granted_history", heir.getName(), vassalName);
                return;
            case InvestitureMode.Petition:
            {
                bool realized = false;
                Actor replacement = RefusesPetition(authority, autonomy) ? FindReplacement(empire, heir, out realized) : null;
                if (replacement == null || !ReplaceKing(vassal, replacement))
                {
                    // 改立不成：为这次改立刚落成的并回人口
                    if (realized) VirtualGenealogySystem.Unrealize(replacement);
                    empire.AddMandate(2);
                    Record(empire, vassal, heir, "investiture_petition_approved_history", heir.getName(), vassalName);
                    return;
                }
                PunishRefusal(empire);
                Record(empire, vassal, replacement, "investiture_petition_refused_history", heir.getName(),
                    vassalName, replacement.getName());
                return;
            }
            case InvestitureMode.SelfProclaimed:
            {
                // 兴兵讨伐时改立的人选只按族谱定，不落成：仗打赢了真要立他时才落成(见 ResolveDefianceWar)
                PersonView replacement = WillWageDefianceWar(empire, vassal) ? ReplacementPerson(empire, heir) : default;
                if (!replacement.Alive || !StartDefianceWar(empire, vassal, heir, replacement))
                {
                    empire.AddMandate(-2);
                    Record(empire, vassal, heir, "investiture_self_ratified_history", heir.getName(), vassalName);
                    return;
                }
                Record(empire, vassal, heir, "investiture_defiance_war_history", heir.getName(), vassalName,
                    replacement.Name);
                return;
            }
        }
    }

    // 推恩令下封国抗不抗命：看兵力对比与积怨(算式见 GraceEdictRules)
    public static bool DefiesPartition(Empire empire, Kingdom vassal)
    {
        float strength = GetMilitaryStrength(vassal) / Mathf.Max(1f, GetMilitaryStrength(empire.CoreKingdom, empire));
        int opinion = World.world?.diplomacy?.getOpinion(vassal, empire.CoreKingdom)?.total ?? 0;
        bool defies = Randy.randomChance(GraceEdictRules.DefianceChance(strength, opinion));
        LogService.LogInfo($"[EmpireCraft][推恩] {vassal.GetKingdomName()}：兵力为朝廷 {strength:0.00} 倍，对朝廷好感 {opinion}，{(defies ? "抗命" : "奉诏")}");
        return defies;
    }

    // 封国拒行推恩令：朝廷打得过就兴兵(胜则除国，见 ResolveDefianceWar)，打不过只得作罢。返回开战了没有
    public static bool AnswerDefiance(Empire empire, Kingdom vassal, Actor heir)
    {
        if (WillWageDefianceWar(empire, vassal) && StartDefianceWar(empire, vassal, heir, default, graceEdict: true)) return true;
        PunishRefusal(empire);
        return false;
    }

    // 请封：封国越占上风，天子越不敢驳回。差值 0~20 时驳回概率约 25%~50%，更大则更低。
    private static bool RefusesPetition(float authority, float autonomy)
    {
        float chance = Mathf.Clamp((40f - (autonomy - authority)) / 80f, 0.05f, 0.5f);
        return Randy.randomChance(chance);
    }

    // 自立：只有核心王国自己有兵、有钱养兵、天命尚在，且有效兵力达到封国 1.5 倍时才敢兴兵，否则只能追认。
    private static bool WillWageDefianceWar(Empire empire, Kingdom vassal)
    {
        if (empire.Mandate < 40 || empire.CoreKingdom.GetMoney() <= 0) return false;
        // 战国诸侯已称王自立，周天子无力过问
        if (ZhouEraSystem.Era(empire) >= ZhouEraSystem.Warring) return false;
        float core = GetMilitaryStrength(empire.CoreKingdom, empire);
        if (core <= 0f) return false;
        return core >= GetMilitaryStrength(vassal) * 1.5f && Randy.randomChance(0.6f);
    }

    private static void PunishRefusal(Empire empire)
    {
        empire.AddMandate(-3);
        FixedFaction vassalFaction = GetVassalFaction(empire);
        if (vassalFaction != null) empire.CoreKingdom.TryIncreaseFactionRatio(vassalFaction, 3);
    }

    // 朝廷一派添几分声势
    public static void RaiseCourtFaction(Empire empire, int amount)
    {
        if (StrongestFaction(empire, FactionType.尊王, FactionType.中央) is { } court) empire.CoreKingdom.TryIncreaseFactionRatio(court, amount);
    }

    private static bool ReplaceKing(Kingdom vassal, Actor replacement)
    {
        if (vassal == null || vassal.isRekt() || replacement == null || replacement.isRekt()) return false;
        replacement.removeFromArmy();
        CityLeaderSummon.StepDown(replacement);
        if (vassal.capital != null && !vassal.capital.isRekt() && replacement.city != vassal.capital)
            replacement.joinCity(vassal.capital);
        OfficeObject office = vassal.GetOffice();
        if (office == null)
        {
            vassal.InitialRegime();
            office = vassal.GetOffice();
        }
        if (office != null)
        {
            office.meta_object = vassal;
            office.SetActor(replacement);
        }
        else
        {
            KingdomRulers.Appoint(vassal, replacement);
        }
        return KingdomRulers.IsRulerOf(PersonView.Of(replacement), vassal);
    }

    #endregion

    #region 不奉诏战争

    private static bool StartDefianceWar(Empire empire, Kingdom vassal, Actor heir, PersonView replacement,
        bool graceEdict = false)
    {
        War war = DiplomacyHelpers.diplomacy.startWar(empire.CoreKingdom, vassal, WarTypeLibrary.normal);
        if (war == null) return false;
        war.SetEmpireWarType(EmpireWarType.不奉诏);
        WarExtension.WarExtraData data = war.GetOrCreate();
        data.investiture_vassal_kingdom_id = vassal.id;
        data.investiture_heir_id = heir.id;
        data.investiture_replacement_id = EncodeReplacement(replacement);
        data.grace_edict_defiance = graceEdict;
        data.defender_kingdom_name = vassal.GetKingdomName();
        if (graceEdict) data.grace_edict_city_ids = vassal.cities.OrderByDescending(city => city == vassal.capital).Select(city => city.id).ToList();
        return true;
    }

    // 宣布的改立人选怎么记(战后先立这一位，史书上写的就是他)：地图上的记单位编号(正数)；没有实体的记族谱身份编号取负
    // (落成换了编号也认得出)；没有人选记 -1。战争的扩展数据只有这一个字段，按正负分开
    private static long EncodeReplacement(PersonView replacement)
    {
        if (replacement.Body != null) return replacement.Body.id;
        return replacement.Identity != null && replacement.Identity.id > 1 ? -replacement.Identity.id : -1L;
    }

    private static PersonalClanIdentity DecodeReplacement(long value) =>
        value < -1L ? SpecificClanManager.getPerson(-value) : value > 0 ? SpecificClanManager.PersonByActorId(value) : null;

    // 帝国一方控制了抗命封国都城过半的区块，就算王师平定。
    public static bool IsDefiantCapitalTaken(War war)
    {
        Kingdom vassal = war?.getMainDefender();
        // 都城一失国都就迁走，所以抗命推恩的认开战时的都城
        List<long> opening = war?.GetOrCreate().grace_edict_city_ids;
        City capital = opening?.Count > 0 ? World.world.cities.get(opening[0]) : vassal?.capital;
        if (capital?.zones == null || capital.isRekt()) return false;
        if (war._list_attackers.Contains(capital.kingdom)) return true;
        // 攻下的城常直接划给当地的郡，郡未必列在攻方名单里：只要已在帝国别家手里就算拿下
        if (capital.kingdom != vassal && war.getMainAttacker()?.GetEmpire() is { } empire && capital.kingdom?.GetEmpire() == empire) return true;
        int total = 0;
        int controlled = 0;
        foreach (TileZone zone in capital.zones)
        {
            if (zone == null || zone.world_edge || zone.city != capital) continue;
            total++;
            Kingdom occupier = capital.GetTileZoneOccupier(zone);
            if (occupier != null && war._list_attackers.Contains(occupier)) controlled++;
        }
        return total > 0 && controlled * 2 >= total;
    }

    // 由 WarPatch.update 每帧调用：封国被灭/都城失守→帝国胜；坚持满 5 年→封国胜。
    public static void CheckDefianceWar(War war)
    {
        if (war == null || war.hasEnded()) return;
        if (war.IsMainDefenderEliminated() || IsDefiantCapitalTaken(war))
            World.world.wars.endWar(war, WarWinner.Attackers);
        else if (war.getDuration() >= DefianceWarYears)
            World.world.wars.endWar(war, WarWinner.Defenders);
    }

    public static void ResolveDefianceWar(War war, WarWinner winner)
    {
        WarExtension.WarExtraData data = war.GetOrCreate();
        Kingdom vassal = World.world.kingdoms.get(data.investiture_vassal_kingdom_id);
        Kingdom core = war.getMainAttacker();
        Empire empire = core?.GetEmpire();
        if (empire == null || empire.isRekt()) return;
        // 推恩令除国：封国可能已在战中被打光，照样要收城设郡
        if (winner == WarWinner.Attackers && data.grace_edict_defiance)
        {
            string defiant = World.world.units.get(data.investiture_heir_id)?.getName() ??
                             SpecificClanManager.PersonByActorId(data.investiture_heir_id)?.name ?? data.defender_kingdom_name;
            GraceEdictService.Abolish(empire, vassal, data.defender_kingdom_name, defiant, data.grace_edict_city_ids);
            return;
        }
        if (vassal == null || vassal.isRekt()) return;
        Actor heir = World.world.units.get(data.investiture_heir_id);
        // 原嗣君仗打着打着死了(或并回了人口)：按族谱认他，照样找他的兄弟改立
        PersonalClanIdentity heirIdentity = heir?.GetPersonalIdentity() ?? SpecificClanManager.PersonByActorId(data.investiture_heir_id);
        string heirName = heir?.getName() ?? heirIdentity?.name ?? "";
        string vassalName = vassal.GetKingdomName();

        if (winner == WarWinner.Attackers)
        {
            Actor replacement = data.investiture_replacement_id > 0 ? World.world.units.get(data.investiture_replacement_id) : null;
            bool realized = false;
            if (replacement == null || replacement.isRekt() || !replacement.isAlive() || replacement.IsRulerPerson())
                // 先立开战时宣布的那一位(没有实体的这时落成复核)，不成再照先后换人
                replacement = FindReplacement(empire, heir, heirIdentity, out realized,
                    DecodeReplacement(data.investiture_replacement_id));
            if (replacement != null && ReplaceKing(vassal, replacement))
            {
                Record(empire, vassal, replacement, "investiture_defiance_empire_won_history", heirName, vassalName,
                    replacement.getName());
                return;
            }
            if (realized) VirtualGenealogySystem.Unrealize(replacement);
        }

        // 王师打赢了却无人可立：仍认原来的嗣君，但不算封国得胜(不添自主、不损天命)，史书照实写
        // (以前也记成"抗诏得胜"，和同一天的"大破某国，凯旋还朝"对不上，群友 2026-12-12)
        if (winner == WarWinner.Attackers)
        {
            Record(empire, vassal, vassal.RulerBody(), "investiture_defiance_no_heir_history",
                RulerPersonText.NameOr(vassal.RulerPerson(), heirName), vassalName);
            return;
        }

        // 封国守住了：天子只能承认，封国此后三十年更加自主
        vassal.GetOrCreate().investiture_defiance_victory_timestamp = World.world.getCurWorldTime();
        empire.AddMandate(-5);
        Record(empire, vassal, vassal.RulerBody(), data.grace_edict_defiance ? "grace_edict_defiance_won_history" : "investiture_defiance_vassal_won_history", RulerPersonText.NameOr(vassal.RulerPerson(), heirName),
            vassalName);
    }

    #endregion

    #region 律令制虚封王爵

    // 律令制王爵的支系承袭。branchHeir 是老藩王这一支的后代，crownCandidate 是按"皇帝兄弟→皇子"
    // 顺序由朝廷另选的人(可能为 null)。返回最终承袭的人；改立时 predecessor 置空(视为新封)。
    // crownCandidate：朝廷改立的人选，真要驳回改立时才找(找人会把虚拟族人落成，以前不论驳不驳回都先找好，用不上的留在地图上)
    public static Actor ResolveVirtualSuccession(Empire empire, KingdomTitle title, Actor branchHeir,
        Func<Actor> crownCandidate, ref PersonalClanIdentity predecessor)
    {
        if (empire?.CoreKingdom == null || title == null || branchHeir == null) return branchHeir;
        int empireCities = empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt())
            .Sum(kingdom => kingdom.countCities());
        int titleCities = title.getCities().Count(city => city != null && !city.isRekt());
        float sizeShare = empireCities <= 0 ? 0f : 100f * titleCities / empireCities;
        float coreShare = 100f - sizeShare;
        float authority = GetSuzerainAuthority(empire, coreShare);
        // 虚封王爵没有独立王国：受封年数和好感取中值
        float autonomy = GetVassalAutonomy(empire, sizeShare, 50f, 50f, 0f);
        InvestitureMode mode = Evaluate(authority, autonomy, IsSelfSuccessionEnacted(empire));
        string titleName = title.data?.name ?? "";
        if (mode == InvestitureMode.Granted) return branchHeir;

        // 请封与自立在律令制下没有军队可恃，驳回时一律直接改立
        bool refuse = mode == InvestitureMode.Petition
            ? RefusesPetition(authority, autonomy)
            : empire.Mandate >= 40 && Randy.randomChance(0.6f);
        Actor crown = refuse ? crownCandidate?.Invoke() : null;
        if (!refuse || crown == null)
        {
            string key = mode == InvestitureMode.Petition
                ? "investiture_petition_approved_history"
                : "investiture_self_ratified_history";
            empire.AddMandate(mode == InvestitureMode.Petition ? 2 : -2);
            Record(empire, null, branchHeir, key, branchHeir.getName(), titleName);
            return branchHeir;
        }
        PunishRefusal(empire);
        Record(empire, null, crown, "investiture_petition_refused_history", branchHeir.getName(), titleName,
            crown.getName());
        predecessor = null;
        return crown;
    }

    #endregion

    // 改立人选，跟律令制王爵的顺序一致：原嗣君的兄弟(同出老藩王一支) → 皇帝的兄弟 → 太子以外的皇子。
    // 列候选不落成(2026-12-01)：地图上的照实体判；虚拟族人按族谱判(能继承、不是太子、在本帝国)
    private static IEnumerable<PersonalClanIdentity> ReplacementCandidates(Empire empire, Actor heir,
        PersonalClanIdentity heirIdentity = null)
    {
        // 太子按人认(立储不落成，没有实体的也是太子)
        long crownPrince = empire.CoreKingdom?.GetHeirPerson().Identity?.id ?? -1L;
        bool IsAvailable(PersonalClanIdentity identity)
        {
            if (KinRoster.Virtual(identity))
                return identity.id != crownPrince && identity.CanHeir() && !RealisticAgeSystem.Overdue(identity) && KinRoster.KingdomOf(identity)?.GetEmpire() == empire;
            return ReplacementFit(empire, heir, identity?._actor);
        }
        IEnumerable<PersonalClanIdentity> Ordered(IEnumerable<(ClanRelation, PersonalClanIdentity)> relatives) => relatives
            .Select(item => item.Item2).Where(IsAvailable).OrderBy(identity => identity.rank);

        heirIdentity ??= heir?.GetPersonalIdentity();
        PersonalClanIdentity emperorIdentity = empire.EmperorPerson.Identity;
        IEnumerable<PersonalClanIdentity> result = Enumerable.Empty<PersonalClanIdentity>();
        if (heirIdentity != null) result = result.Concat(Ordered(SpecificClanManager.GetSiblingsWithRelation(heirIdentity)));
        // 分封制：天子另立只在这一国先君的诸子里挑，不派王室的人去(见 ZhouSuccession)
        if (ZhouSuccession.Applies(empire.CoreKingdom)) return result;
        if (emperorIdentity != null)
            result = result.Concat(Ordered(SpecificClanManager.GetSiblingsWithRelation(emperorIdentity)))
                .Concat(Ordered(SpecificClanManager.getChildren(emperorIdentity)));
        return result;
    }

    // 地图上的人能不能改立为封国之君
    private static bool ReplacementFit(Empire empire, Actor heir, Actor actor)
    {
        if (actor == null || actor.isRekt() || !actor.isAlive() || actor.IsRulerPerson() || heir != null && actor == heir) return false;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        return identity != null && actor.id != (empire.CoreKingdom?.GetHeir()?.id ?? -1L) && identity.CanHeir() &&
               actor.kingdom?.GetEmpire() == empire && !actor.HasVirtualEnfeoff(empire);
    }

    // 改立人选(人物视图，不落成)
    private static PersonView ReplacementPerson(Empire empire, Actor heir)
    {
        PersonalClanIdentity first = ReplacementCandidates(empire, heir).FirstOrDefault();
        return first == null ? default : KinRoster.OnMap(first) ? PersonView.Of(first._actor) : PersonView.Of(first);
    }

    // 真要改立时找人：照上面的先后，地图上的原样取；虚拟族人这时落成，落成后照实体复核(ReplacementFit)，
    // 不合格的当场并回人口、往下换一位(至多落成两位)。realized：返回的人是不是这次刚落成的(改立不成要并回)
    private static Actor FindReplacement(Empire empire, Actor heir, out bool realized) =>
        FindReplacement(empire, heir, null, out realized);

    // heirIdentity：原嗣君的族谱身份(他已不在地图上时用)；preferred：先试的那一位(开战时宣布的人选)
    private static Actor FindReplacement(Empire empire, Actor heir, PersonalClanIdentity heirIdentity, out bool realized,
        PersonalClanIdentity preferred = null)
    {
        realized = false;
        int tries = 0;
        IEnumerable<PersonalClanIdentity> order = ReplacementCandidates(empire, heir, heirIdentity);
        if (preferred != null && preferred.is_alive) order = new[] { preferred }.Concat(order);
        var seen = new HashSet<long>();
        foreach (PersonalClanIdentity person in order)
        {
            if (person == null || !seen.Add(person.id)) continue;
            if (!KinRoster.Virtual(person))
            {
                Actor body = person.is_virtual ? person.Realize() : person._actor;
                if (ReplacementFit(empire, heir, body)) return body;
                continue;
            }
            if (tries++ >= 2) continue;
            Actor actor = KinRoster.RealizeFirst(new[] { person }, candidate => ReplacementFit(empire, heir, candidate), 1);
            if (actor == null) continue;
            realized = true;
            return actor;
        }
        return null;
    }

    private static void Record(Empire empire, Kingdom vassal, Actor actor, string key, params object[] args)
    {
        // 西方帝国(古典共和、西方封建)用西式措辞：皇帝授封而非"天子册封"
        if (PersonalUnionService.IsUnionRegime(empire.CoreKingdom) && LM.Has(key + "_western")) key += "_western";
        string content = string.Format(LM.Get(key), args);
        empire.RecordHistory(directContent: content, actorId: actor?.id ?? -1L,
            kingdomId: vassal?.id ?? empire.CoreKingdom?.id ?? -1L);
        // 正常册封是例行公事，只记入史书，不发世界消息
        if (!key.StartsWith("investiture_granted_history"))
            EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(content, vassal ?? empire.CoreKingdom);
    }
}
