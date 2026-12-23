using System.Collections.Generic;
using System;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 律法的文字助手：宽严、司法、律条、刑罚、量刑两边砝码的悬停写法，在押与要人名单。
// 页面见 UI/Shell/Pages 的 LawPage、SentencingBoard 与 SpecificClanWindow.Justice。未发觉的罪行(GetPendingCrimes)是秘密，不在律法页显示
public static class LawPanel
{

    #region 执法

    // 宽严的悬停：各项构成(加减)，再写后果(犯罪多少、量刑加减一等的机会、罚金刑期、恩赦)
    internal static string StanceTip(LawStanceInfo stance)
    {
        var lines = stance.Breakdown.Select(factor => $"{factor.Label}  {Signed(factor.Value)}").ToList();
        if (lines.Count == 0) lines.Add(LM.Get("law_tip_stance_none"));
        lines.Add("");
        lines.Add(string.Format(LM.Get("law_tip_crime_rate"), stance.CrimeRateFactor.ToString("0.00")));
        // 宽严在量刑天平上的砝码：严苛压罪责、宽仁压情面(见 SentencingScale)
        if (stance.Severity > 0.001f)
            lines.Add(string.Format(LM.Get("law_tip_shift_harsh"), SentencingScale.HarshFactor(stance.Severity).ToString("0.00")));
        else if (stance.Severity < -0.001f)
            lines.Add(string.Format(LM.Get("law_tip_shift_lenient"), SentencingScale.LenientFactor(stance.Severity).ToString("0.00")));
        lines.Add(string.Format(LM.Get("law_tip_fine_prison"), stance.FineFactor.ToString("0.00"), stance.PrisonFactor.ToString("0.00")));
        if (stance.AmnestyChance > 0f) lines.Add(string.Format(LM.Get("law_tip_amnesty_chance"), $"{stance.AmnestyChance:P0}"));
        if (stance.Tier == LawStanceTier.严苛) lines.Add(LM.Get("law_tip_harsh_note"));
        return string.Join("\n", lines);
    }

    internal static string JudicialTip(JudicialStrengthInfo judicial)
    {
        var lines = judicial.Breakdown.Select(factor => $"{factor.Label}  ×{factor.Value:0.00}").ToList();
        lines.Add(LM.Get("law_tip_judicial_note"));
        return string.Join("\n", lines);
    }

    private static string Signed(float value) => (value >= 0f ? "+" : "") + value.ToString("0.00");

    #endregion

    #region 现行律条

    // 律名悬停：律文；改过的写原律与每一处改动的缘由；十恶、株连
    internal static string LawTip(EffectiveLawInfo law, List<(PunishmentLevel before, PunishmentLevel after, List<string> notes)> changes)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(law.Description)) lines.Add(law.Description);
        if (changes.Count > 0)
        {
            lines.Add(string.Format(LM.Get("law_tip_original"), EmpireLawSystem.GetPunishmentsText(law.BasePunishments)));
            foreach ((PunishmentLevel before, PunishmentLevel after, List<string> notes) in changes)
                lines.Add(string.Format(LM.Get("law_tip_change"), EmpireLawSystem.GetPunishmentName(before), EmpireLawSystem.GetPunishmentName(after),
                    string.Join(Separator, notes.Select(EmpireLawSystem.FormatNote).Where(text => !string.IsNullOrEmpty(text)))));
        }
        else if (law.AdaptationNotes != null && law.AdaptationNotes.Count > 0)
        {
            // 对不上逐项的改法(规则改了)：只写原律与说明
            lines.Add(string.Format(LM.Get("law_tip_original"), EmpireLawSystem.GetPunishmentsText(law.BasePunishments)));
            lines.AddRange(law.AdaptationNotes.Select(EmpireLawSystem.FormatNote).Where(text => !string.IsNullOrEmpty(text)));
        }
        if (law.Grave) lines.Add(LM.Get("law_tip_grave"));
        if (law.Law?.AffectDescendants == true) lines.Add(LM.Get("law_tip_descendants"));
        return string.Join("\n", lines);
    }

    // 现行刑罚：照律施行的照写；时代、政体改过的写"原刑→今刑"(原刑灰、今刑橙，致死的红)。
    // 逐项改法与 EmpireLawSystem 的 Adapt 同一套规则(EmpireLawEras)；对不上现行刑罚时退回"原律 → 现行"整串
    internal static string PunishmentsText(EffectiveLawInfo law, PenalView view,
        out List<(PunishmentLevel before, PunishmentLevel after, List<string> notes)> changes)
    {
        changes = new List<(PunishmentLevel before, PunishmentLevel after, List<string> notes)>();
        var mapped = new List<(PunishmentLevel before, PunishmentLevel after, List<string> notes)>();
        foreach (PunishmentLevel punishment in law.BasePunishments ?? new List<PunishmentLevel>())
        {
            if (punishment == PunishmentLevel.无罪) continue;
            var notes = new List<string>();
            mapped.Add((punishment, Adapt(punishment, view, notes), notes));
        }
        var effective = new HashSet<PunishmentLevel>((law.EffectivePunishments ?? new List<PunishmentLevel>())
            .Where(punishment => punishment != PunishmentLevel.无罪));
        if (mapped.Count == 0) return LM.Get("law_outcome_no_punishment");
        if (!effective.SetEquals(mapped.Select(item => item.after).Where(punishment => punishment != PunishmentLevel.无罪)))
            return EmpireLawSystem.GetPunishmentsText(law.BasePunishments).ColorString(WideKit.Muted) + " → ".ColorString(WideKit.Muted) +
                   EmpireLawSystem.GetPunishmentsText(law.EffectivePunishments).ColorString(WideKit.Orange);
        var targets = new HashSet<PunishmentLevel>(mapped.Where(item => item.before != item.after).Select(item => item.after));
        var parts = new List<string>();
        foreach ((PunishmentLevel before, PunishmentLevel after, List<string> notes) in mapped)
        {
            string part;
            if (before == after)
            {
                // 别的刑罚改成了它：只在改动那一处写
                if (targets.Contains(after)) continue;
                part = EmpireLawSystem.GetPunishmentName(after).ColorString(IsLethal(after) ? WideKit.Red : WideKit.Value);
            }
            else
            {
                changes.Add((before, after, notes));
                part = EmpireLawSystem.GetPunishmentName(before).ColorString(WideKit.Muted) + "→".ColorString(WideKit.Muted) +
                       (after == PunishmentLevel.无罪 ? LM.Get("law_outcome_no_punishment") : EmpireLawSystem.GetPunishmentName(after))
                       .ColorString(IsLethal(after) ? WideKit.Red : WideKit.Orange);
            }
            if (!parts.Contains(part)) parts.Add(part);
        }
        return string.Join(Separator, parts);
    }

    internal static string CategoryName(LawCategory category)
    {
        string key = "law_category_" + category;
        return LM.Has(key) ? LM.Get(key) : category.ToString();
    }

    #endregion

    #region 近来卷宗

    #endregion

    #region 在押之人

    // 全境在押的人：本国与(帝国之内)各成员国的狱中，新下狱的在前
    public static List<PersonalClanIdentity> RealmPrisoners(Kingdom realm)
    {
        var result = new List<PersonalClanIdentity>();
        if (realm?.data == null || realm.isRekt()) return result;
        var seen = new HashSet<long>();
        var scope = new List<Kingdom> { realm };
        Empire empire = EmpireLawSystem.RealmEmpire(realm);
        if (empire?.kingdoms_list != null)
            scope.AddRange(empire.kingdoms_list.Where(member => member?.data != null && !member.isRekt() && member != realm));
        foreach (Kingdom kingdom in scope)
        foreach (PersonalClanIdentity person in EmpireLawSystem.GetPrisoners(kingdom))
            if (person != null && seen.Add(person.id)) result.Add(person);
        return result.OrderByDescending(person => person.law_imprisonment?.since ?? -1d).ToList();
    }

    // 还要关几年(与 EmpireLawSystem.GetImprisonmentYearsLeft 同算法，按族谱身份算)
    public static int YearsLeft(LawImprisonment imprisonment) =>
        imprisonment == null ? 0 : Mathf.Max(1, imprisonment.years - Date.getYearsSince(imprisonment.since));

    #endregion

    #region 人物的刑狱

    #endregion

    #region 量刑天平

    private const int MaxScaleRows = 24;

    internal static string BailText(PersonView person, LawBail bail, string condition) => condition switch
    {
        "bond" => string.Format(LM.Get("law_bail_bond"), bail?.bond > 0 ? bail.bond : EmpireLawSystem.BailBond),
        "guarantor" => string.Format(LM.Get("law_bail_guarantor"), bail != null && bail.guarantor >= 0
            ? SpecificClanManager.getPerson(bail.guarantor)?.name ?? ""
            : EmpireLawSystem.FindGuarantor(person)?.name ?? ""),
        _ => LM.Get("law_bail_" + condition)
    };

    // 要人：本朝(帝国连同成员国)在世的成年人里，储君、宗室、藩王与成员国君主、在任官员、城主、宠臣、有爵封的；君主本人不论。
    // 再加辖内有未发之罪或在押的虚拟族人(见 AddVirtualSuspects)
    internal static List<(PersonView person, string role, SentencingScaleInfo info)> ScaleBoardPeople(Kingdom realm)
    {
        var result = new List<(PersonView person, string role, SentencingScaleInfo info)>();
        if (World.world?.units == null) return result;
        Empire empire = EmpireLawSystem.RealmEmpire(realm);
        var kingdoms = new HashSet<Kingdom> { realm };
        if (empire?.kingdoms_list != null)
            foreach (Kingdom member in empire.kingdoms_list)
                if (member?.data != null && !member.isRekt()) kingdoms.Add(member);
        Actor ruler = EmpireLawSystem.RealmRulerPerson(realm).Body;
        Actor heir = realm.HasHeir() ? realm.GetHeir() : null;
        Actor favourite = empire != null ? FavouriteSystem.Of(empire) : null;
        foreach (Actor actor in World.world.units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor == ruler || actor.IsWarMachine()) continue;
            if (actor.kingdom == null || !kingdoms.Contains(actor.kingdom)) continue;
            bool royal = actor == heir || EmpireLawSystem.IsRoyalKin(actor, realm);
            // 纯净地图下为办事落成的城主不设原版 City.leader、按城官职认(见 CityLeaders)：他有官身，得在官员之前认，不然写成"官员"；
            // 原版城主实体(有小人的模式、古战的城)照旧先认官员再认城主，显示不变
            bool dataLeader = PureMapMode.Enabled && !actor.isCityLeader() && actor.IsCityLeaderPerson();
            string role = actor == heir ? LM.Get("law_scale_heir")
                : actor == favourite ? LM.Get("law_scale_role_favourite")
                : actor.IsRulerPerson() ? LM.Get("law_scale_role_king")
                : royal ? LM.Get("law_scale_royal_kin")
                : dataLeader ? LM.Get("law_scale_role_city")
                : actor.IsOnOffice() ? LM.Get("law_scale_role_official")
                : actor.isCityLeader() ? LM.Get("law_scale_role_city")
                : actor.HasTitle() || actor.GetPeeragesLevel() != PeeragesLevel.peerages_6 ? LM.Get("law_scale_role_noble")
                : null;
            if (role == null) continue;
            result.Add((PersonView.Of(actor), role, EmpireLawSystem.GetScale(actor, actor.kingdom)));
        }
        // 储君没有实体(立储不落成)：照人物视图列上，同地图上的储君(成年、在辖内；族谱记的城没了的算本国)
        PersonView virtualHeir = realm.GetHeirPerson();
        if (virtualHeir.Virtual && virtualHeir.Adult)
        {
            Kingdom heirKingdom = virtualHeir.Kingdom;
            if (heirKingdom == null || kingdoms.Contains(heirKingdom))
                result.Add((virtualHeir, LM.Get("law_scale_heir"), EmpireLawSystem.GetScale(virtualHeir, heirKingdom ?? realm)));
        }
        // 纯净地图下宠臣、在任官员多半没有实体(2026-12-01 第 7 期)：照人物视图列上(成年、算在辖内；宠臣在先)
        var listed = new HashSet<long>(result.Select(item => item.person.Id));
        void AddData(PersonView person, string role)
        {
            if (!person.Virtual || !person.Adult || person.Id <= 0 || listed.Contains(person.Id)) return;
            Kingdom home = EmpireCraft.Scripts.Regimes.FactionPeople.KingdomOf(person);
            if (home != null && !kingdoms.Contains(home)) return;
            listed.Add(person.Id);
            result.Add((person, role, EmpireLawSystem.GetScale(person, home ?? realm)));
        }
        // 纯数据的城主(2026-12-02 第 7 期第 4 步，城官职上的任上者，见 CityLeaders)照城主列
        string DataRole(PersonView person) => EmpireLawSystem.IsRoyalKin(person, realm) ? LM.Get("law_scale_royal_kin")
            : person.IsCityLeader ? LM.Get("law_scale_role_city") : LM.Get("law_scale_role_official");
        if (empire != null)
        {
            AddData(FavouriteSystem.Person(empire), LM.Get("law_scale_role_favourite"));
            foreach (PersonView holder in EmpireCraft.Scripts.Regimes.FactionPeople.VirtualHolders(empire))
                AddData(holder, DataRole(holder));
        }
        // 各城的城主：不在帝国里的国也列上(上面的任上者名单只有帝国才有)
        foreach (Kingdom kingdom in kingdoms)
            foreach (City city in kingdom.cities ?? new List<City>())
            {
                PersonView governor = city.LeaderPerson();
                if (governor.Virtual) AddData(governor, DataRole(governor));
            }
        AddVirtualSuspects(result, realm, kingdoms, virtualHeir.Virtual ? virtualHeir.Identity : null, listed);
        return result.OrderByDescending(item => item.info.MercyWeight / Mathf.Max(0.01f, item.info.GuiltWeight))
            .ThenByDescending(item => item.person.Renown).Take(MaxScaleRows).ToList();
    }

    // 虚拟族人(族谱在世、地图上没有实体)里辖内有未发之罪或在押的成年人。身份照族谱判：宗室；有官名快照的算官员；
    // 有爵封的(扩展数据或族谱快照)；其余在押的写在押、没有身份的写白身。封君是地图上的人，虚拟族人当不上；
    // 没有实体的储君(立储不落成)、宠臣、在任的数据官员与城主上面已单列(listed)，这里跳过
    private static void AddVirtualSuspects(List<(PersonView person, string role, SentencingScaleInfo info)> result, Kingdom realm,
        HashSet<Kingdom> kingdoms, PersonalClanIdentity heir, HashSet<long> listed)
    {
        foreach (PersonalClanIdentity identity in SpecificClanManager._globalPersonLookup.Values)
        {
            if (identity == null || !identity.is_alive || !identity.is_virtual || identity.id == heir?.id ||
                identity.actor_id > 0 && listed.Contains(identity.actor_id)) continue;
            bool imprisoned = EmpireLawSystem.IsImprisoned(identity);
            if (!imprisoned && (identity.crime_records == null || identity.crime_records.Count == 0)) continue;
            if (!KinRoster.Virtual(identity)) continue;
            PersonView person = PersonView.Of(identity);
            Kingdom kingdom = person.Kingdom;
            if (kingdom == null || !kingdoms.Contains(kingdom) || !person.Adult) continue;
            if (!imprisoned && EmpireLawSystem.PendingCrimes(person).Count == 0) continue;
            string role = EmpireLawSystem.IsRoyalKin(person, realm) ? LM.Get("law_scale_royal_kin")
                : !string.IsNullOrWhiteSpace(identity.officeName) ? LM.Get("law_scale_role_official")
                : EmpireLawSystem.VirtualPeerage(identity) != PeeragesLevel.peerages_6 || EmpireLawSystem.VirtualHasTitle(identity)
                    ? LM.Get("law_scale_role_noble")
                : imprisoned ? LM.Get("law_person_imprisoned_tag") : RoyalStyle.PostOf(identity);
            result.Add((person, role, EmpireLawSystem.GetScale(person, kingdom)));
        }
    }

    // 悬停：两边的砝码各一段，末行天平
    internal static string ScaleTipText(List<LawFactor> guilt, List<LawFactor> mercy, float guiltWeight, float mercyWeight, int shift,
        bool mercyIgnored)
    {
        var lines = new List<string>
        {
            string.Format(LM.Get("law_scale_tip_guilt"), guiltWeight.ToString("0.00"),
                guilt.Count == 0 ? "—" : EmpireLawSystem.WeightsText(guilt)),
            string.Format(LM.Get("law_scale_tip_mercy"), mercyWeight.ToString("0.00"),
                mercy.Count == 0 ? "—" : EmpireLawSystem.WeightsText(mercy)) + (mercyIgnored && mercy.Count > 0 ? " " + LM.Get("law_scale_tip_ignored") : ""),
            string.Format(LM.Get("law_scale_tip_verdict"), EmpireLawSystem.ShiftText(shift))
        };
        return string.Join("\n", lines);
    }

    // 卷宗悬停里的天平(存在卷宗上的砝码，见 EmpireLawSystem.FinishCase)；没过天平的旧卷宗为空
    internal static string CaseScaleText(LawCaseRecord record)
    {
        if (record == null || (record.scale_guilt == null || record.scale_guilt.Count == 0) &&
            (record.scale_mercy == null || record.scale_mercy.Count == 0)) return null;
        return ScaleTipText(EmpireLawSystem.ScaleFactors(record.scale_guilt), EmpireLawSystem.ScaleFactors(record.scale_mercy),
            record.scale_guilt_weight, record.scale_mercy_weight, record.scale_shift, record.scale_mercy_ignored);
    }

    #endregion

    #region 部件与小工具

    // 本国的时代与政体(与 EmpireLawSystem 的 PenalRegime 同口径)
    internal struct PenalView
    {
        public Kingdom Realm;
        public int EraTier;
        public bool Modern;
        public bool AbolishDeath;

        public static PenalView Of(Kingdom realm)
        {
            bool modern = EmpireLawSystem.IsModernLaw(realm);
            return new PenalView
            {
                Realm = realm,
                EraTier = EmpireLawSystem.GetEraTier(realm),
                Modern = modern,
                AbolishDeath = modern && !EmpireLawSystem.KeepsDeathPenalty(realm)
            };
        }
    }

    // 一种刑罚按时代、政体改成什么：直接问律法核心(同一套 EmpireLawEras 规则)；notes 收集用到的说明键
    private static PunishmentLevel Adapt(PunishmentLevel punishment, PenalView view, List<string> notes) =>
        EmpireLawSystem.AdaptPunishment(view.Realm, punishment, notes);

    internal static bool IsLethal(PunishmentLevel punishment) =>
        punishment == PunishmentLevel.死刑 || punishment == PunishmentLevel.夷三族;

    private static string Separator => LM.Has("law_list_separator") ? LM.Get("law_list_separator") : ", ";

    // 表格里只写年(格子窄)，悬停写全日期
    internal static string YearText(double timestamp, string date) =>
        timestamp >= 0d ? string.Format(LM.Get("clan_lineage_year"), Date.getYear(timestamp)) : date ?? "";

    internal static string FullDate(double timestamp, string date) =>
        !string.IsNullOrEmpty(date) ? date : timestamp >= 0d ? Date.getDate(timestamp) : "";

    // 点人：在世的打开人物窗口，已故的(有族谱)打开生平列传
    internal static UnityAction PersonAction(long actorId, long identityId)
    {
        Actor actor = actorId >= 0L ? World.world?.units?.get(actorId) : null;
        if (actor?.data != null && !actor.isRekt() && actor.isAlive()) return () => OpenActor(actor);
        PersonalClanIdentity identity = identityId >= 0L ? SpecificClanManager.getPerson(identityId) : null;
        if (identity?._specificClan == null) return null;
        return () => SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Biography);
    }

    // 点人(按人物)：地图上的打开人物窗口，虚拟族人打开族谱生平(那里有量刑天平与神力)
    internal static UnityAction OpenPerson(PersonView person)
    {
        Actor body = person.Body;
        if (body != null) return () => OpenActor(body);
        PersonalClanIdentity identity = person.Identity;
        if (identity?._specificClan == null) return null;
        return () => SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Biography);
    }

    private static void OpenActor(Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive()) return;
        UIHelper.actorClick(actor);
    }

    #endregion
}
