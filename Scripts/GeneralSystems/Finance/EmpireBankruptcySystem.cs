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

// 国库亏空(帝国核心国库 <0)：朝廷发不出军饷。
//   · 军饷断绝：除京师(帝国核心王国的首都)外，各城兵额为 0，地方驻军就地解散(见 CityPatch 的兵额补丁)；
//   · 地方离心：每年亏空越久，成员国越容易离开——
//       军府(节度使)与自主性强的(可自募军队、自办外交、不供养中央军)拥兵自立，打独立战争；
//       自主性弱的就近投靠正在与朝廷交战的叛军，举地归附；附近没有叛军的才偶尔自立；
//   · 前现代正统按当前亏空状况有界扣分；现代/过渡政体保留原有年度事件法统扣分。
// 国库转正后亏空结束。每年由 ConstitutionalEconomySystem 的年度结算调用。
public static class EmpireBankruptcySystem
{
    private const float BaseChance = 0.05f;
    private const float ChancePerYear = 0.04f;
    private const float MaxChance = 0.75f;
    private const float JiedushiFactor = 2f;
    // 自主性强的成员(多是封建封地)离去 1.5 → 0.75 倍(用户 2026-10-21 选"破产离散降频")
    private const float AutonomousFactor = 0.75f;
    private const float StrandedFactor = 0.25f;
    private const float MaxLossShare = 0.5f;
    private const float NearbyRebelDistance = 60f;

    // 国库亏空；新财政下国库不记成负数，京畿四分之一以上的城欠着治理、驻军、军费也算朝廷发不出饷
    public static bool IsBankrupt(Empire empire) =>
        empire?.CoreKingdom != null && !empire.CoreKingdom.isRekt() &&
        (empire.CurrentMoney < 0 || TreasurySystem.Enabled(empire.CoreKingdom) && InArrears(empire.CoreKingdom));

    private static bool InArrears(Kingdom core)
    {
        if (core.cities == null || core.cities.Count == 0) return false;
        int owing = 0;
        foreach (City city in core.cities)
        {
            CityStabilityData state = city?.data == null ? null : city.GetOrCreate().stability;
            if (state != null && state.owner_id == core.id && state.arrears > 0) owing++;
        }
        return owing * 4 >= core.cities.Count;
    }

    // 亏空期间只有京师养得起兵
    public static bool IsUnpaidGarrison(City city)
    {
        try
        {
            Kingdom kingdom = city?.kingdom;
            if (kingdom == null || kingdom.isRekt()) return false;
            if (TreasurySystem.Enabled(city)) return city != kingdom.GetEmpire()?.CoreKingdom?.capital &&
                city.GetOrCreate().stability?.withdrawn == true;
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.isRekt() || !IsBankrupt(empire)) return false;
            return city != empire.CoreKingdom.capital;
        }
        catch
        {
            return false;
        }
    }

    public static void Update(Empire empire, ConstitutionalEconomyState state)
    {
        if (state == null || empire?.CoreKingdom == null || World.world == null) return;
        MonarchyLegitimacy.Invalidate(empire);
        if (!IsBankrupt(empire))
        {
            if (state.bankrupt_since >= 0d)
                EventRecorder.Record(empire, string.Format(LM.Get("bankruptcy_end_history"), empire.GetEmpireFullName()));
            state.bankrupt_since = -1d;
            return;
        }
        if (state.bankrupt_since < 0d)
        {
            state.bankrupt_since = World.world.getCurWorldTime();
            EventRecorder.Record(empire, string.Format(LM.Get("bankruptcy_start_history"), empire.GetEmpireFullName()));
            return;
        }
        int years = Date.getYearsSince(state.bankrupt_since);
        // 前现代亏空是有界的现状贡献，财政恢复即解除，不再永久累扣原始法统。
        if (!MonarchyLegitimacy.Applies(empire)) empire.AddMandate(-Mathf.Min(5, 1 + years / 5));
        try
        {
            Disintegrate(empire, years);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 国库亏空离心失败: {exception.Message}");
        }
    }

    private static void Disintegrate(Empire empire, int years)
    {
        Kingdom core = empire.CoreKingdom;
        // 新财政逐城评估欠款、稳定恢复和撤军，普通州郡不再随机拆分；
        // 但拥兵的节度使、藩镇照样趁朝廷发不出饷拥兵自立(以前新财政下整段跳过，节度使从来不反)
        bool cityLevel = TreasurySystem.Enabled(core);
        // 开国气象(统一战争期间、统一后三十年)财政再难也不解体(见 UnificationSystem)
        if (UnificationSystem.InGrace(core)) return;
        // 霸府时局里朝廷本就不养诸镇，诸镇也不自立(见 HegemonCourt)
        if (HegemonCourt.Figurehead(empire)) return;
        // 不许自立(见 SecessionGate)：亏空不离心(先离开后开战，Empire.leave 那道门拦不到)
        if (SecessionGate.Forbids("亏空自立", empire.GetEmpireName())) return;
        float chance = Mathf.Min(MaxChance, BaseChance + ChancePerYear * years);
        List<Kingdom> rebels = RebellionSnowballSystem.FindRebels(empire, core).ToList();
        // 新入帝国十年内、神力拉入未满期的不因亏空离去(见 MembershipCooldown)
        List<Kingdom> members = empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt() &&
                kingdom != core && !kingdom.IsFactionRebelling() && !kingdom.IsLocalRebelling() &&
                !kingdom.getWars().Any() && MembershipCooldown.Settled(kingdom))
            .OrderBy(_ => UnityEngine.Random.value).ToList();
        int budget = Math.Max(1, Mathf.CeilToInt(members.Count * MaxLossShare));
        int lost = 0;
        foreach (Kingdom member in members)
        {
            if (lost >= budget || empire.isRekt() || core.isRekt()) break;
            bool jiedushi = member.GetKingdomType() == KingdomType.LvLing_jiedushi ||
                            member.GetKingdomType() == KingdomType.LvLing_duhufu;
            bool autonomous = member.HasRulerPerson() && (jiedushi || IsAutonomous(member));
            if (cityLevel && (!autonomous || !RebellionSystem.CanAttempt(member))) continue;
            Kingdom rebel = autonomous ? null : FindNearbyRebel(member, rebels);
            float factor = jiedushi ? JiedushiFactor
                : autonomous ? AutonomousFactor
                : rebel != null ? 1f
                : member.HasRulerPerson() ? StrandedFactor : 0f;
            if (UnityEngine.Random.value >= chance * factor) continue;
            if (rebel != null ? Defect(empire, member, rebel) : DeclareIndependence(empire, core, member)) lost++;
        }
    }

    // 自主性强：可自募军队、自办外交、不供养中央军
    private static bool IsAutonomous(Kingdom kingdom)
    {
        Regime regime = kingdom.GetRegime();
        return regime != null && regime.IsAllowArmy() && regime.IsAllowDiplomacy() && !regime.IsAllowSupportCenterArmy();
    }

    // 与本国接壤的叛军优先，其次是首都相距不远的
    private static Kingdom FindNearbyRebel(Kingdom member, List<Kingdom> rebels)
    {
        if (rebels.Count == 0 || member.cities == null) return null;
        Kingdom bordering = rebels.FirstOrDefault(rebel => !rebel.isRekt() && member.cities.Any(city =>
            city?.neighbours_cities != null && city.neighbours_cities.Any(other => other?.kingdom == rebel)));
        if (bordering != null) return bordering;
        WorldTile home = member.capital?.getTile(false);
        if (home == null) return null;
        return rebels.Where(rebel => !rebel.isRekt() && rebel.capital?.getTile(false) != null)
            .Select(rebel => (rebel, distance: Toolbox.DistTile(home, rebel.capital.getTile(false))))
            .Where(pair => pair.distance <= NearbyRebelDistance)
            .OrderBy(pair => pair.distance).Select(pair => pair.rebel).FirstOrDefault();
    }

    private static bool Defect(Empire empire, Kingdom member, Kingdom rebel)
    {
        string name = member.GetKingdomFullName();
        PersonView defector = member.RulerPerson();
        City capital = member.capital;
        int moved = 0;
        foreach (City city in member.cities.ToList().OrderBy(city => city == capital ? 1 : 0))
        {
            if (city == null || city.isRekt()) continue;
            city.joinAnotherKingdom(rebel, pCaptured: true, pRebellion: true);
            if (city.kingdom == rebel) moved++;
        }
        if (moved == 0) return false;
        // 举城投贼记在原来那一国之主身上(量刑天平的叛逆砝码)
        // (纯数据君主没有实体，直接记在族谱身份上，同 NoteDefiance)
        EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteDefiance(defector, true);
        EventRecorder.Record(empire, person: rebel.RulerPerson(), logKingdom: rebel, text: string.Format(
            LM.Get("bankruptcy_defect_history"), empire.GetEmpireFullName(), name, rebel.GetKingdomFullName()));
        return true;
    }

    private static bool DeclareIndependence(Empire empire, Kingdom core, Kingdom member)
    {
        if (!member.HasRulerPerson()) return false;
        empire.leave(member);
        War war = DiplomacyHelpers.wars.newWar(member, core, WarTypeLibrary.normal);
        war?.SetEmpireWarType(EmpireWarType.地方独立);
        EventRecorder.Record(empire, person: member.RulerPerson(), logKingdom: member, text: string.Format(
            LM.Get("bankruptcy_independence_history"), empire.GetEmpireFullName(), member.GetKingdomFullName()));
        return true;
    }
}
