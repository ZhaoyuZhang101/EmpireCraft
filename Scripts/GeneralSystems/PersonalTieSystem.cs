using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 个人恩怨(用户 2026-10-19 选"个人恩怨")：要人之间的恩主/门生、宿敌，记在族谱身份上(每人至多三条，见 PersonalClanIdentity.ties)。
//   结缘/结仇：被弹劾去职(与弹劾一派的首领)；要人被杀(死者的子与兄弟与凶手，杀亲之仇)；被俘放归、赎回(与胜方统领)；
//   殿试及第(以当朝首辅为座主)。
//   每年结算(只看在世的实体要人，一人一年至多一件事)：
//     · 构陷：同朝为官的宿敌，名望不低于对方的一边有一成机会使对方去职；
//     · 复仇：有杀亲之仇的，有五分机会遣刺客，三成五得手(刺君主减半)；
//       构陷得逞、遣刺客得手都暗中记罪(陷害、杀人，刺本国君主是谋反)，日后由查案发现(见 LawEvents)；
//     · 投敌：与本国君主有仇的统领、官员，本国正与人交战时有五分机会投奔敌国；
//   朝堂：恩主被弹劾，在朝为官的门生每人使弹劾难成一成(至多两成)；弹劾宿敌易成一成五(见 CourtSystem.TryImpeach)。
//   恩怨写进双方生平(大事)，列传里列出(见 BiographySystem.Compose)。
public static class PersonalTieSystem
{
    public const int Patron = 1, Protege = 2, Rival = 3;
    public const string CauseImpeached = "impeached", CauseKinKilled = "kin_killed", CauseCaptured = "captured",
        CauseExam = "exam", CauseDismissed = "dismissed", CauseRank = "rank", CauseFavourite = "favourite";
    private const int MaxTies = 3, MaxAvengers = 3;
    private const float FrameChance = 0.1f, RevengeChance = 0.05f, RevengeSuccess = 0.35f, DefectChance = 0.05f;

    #region 结缘结仇

    private static void Add(PersonalClanIdentity owner, PersonalClanIdentity other, int kind, string cause)
    {
        if (owner == null || other == null || owner.id == other.id || World.world == null) return;
        owner.ties ??= new List<PersonalTie>();
        owner.ties.RemoveAll(tie => tie == null || tie.other == other.id);
        if (owner.ties.Count >= MaxTies)
        {
            // 满了先挤掉最早的恩主/门生，都是宿敌就挤掉最早的宿敌
            PersonalTie drop = owner.ties.Where(tie => tie.kind != Rival).OrderBy(tie => tie.since).FirstOrDefault() ??
                               owner.ties.OrderBy(tie => tie.since).First();
            owner.ties.Remove(drop);
        }
        owner.ties.Add(new PersonalTie { other = other.id, kind = kind, cause = cause, since = World.world.getCurWorldTime() });
        if (kind == Rival && cause == CauseKinKilled) Avengers?.Add(owner.id);
    }

    public static void MakeRivals(Actor a, Actor b, string cause)
    {
        PersonalClanIdentity ia = a?.GetPersonalIdentity(), ib = b?.GetPersonalIdentity();
        if (ia == null || ib == null || ia.id == ib.id || TieOf(ia, ib.id)?.kind == Rival) return;
        Add(ia, ib, Rival, cause);
        Add(ib, ia, Rival, cause);
        string text = LM.Get("tie_cause_" + cause);
        BiographySystem.Note(a, string.Format(LM.Get("bio_tie_rival"), b.getName(), text), b);
        BiographySystem.Note(b, string.Format(LM.Get("bio_tie_rival"), a.getName(), text), a);
    }

    // 按人结仇(一方没有实体，如挂名的统领被俘，见 BattleDrama)：两边都在地图上的照上；不然按族谱记，生平记进人物视图
    public static void MakeRivals(PersonView a, PersonView b, string cause)
    {
        if (a.Body != null && b.Body != null)
        {
            MakeRivals(a.Body, b.Body, cause);
            return;
        }
        PersonalClanIdentity ia = a.Identity, ib = b.Identity;
        if (!a.Alive || !b.Alive || ia == null || ib == null || ia.id == ib.id || TieOf(ia, ib.id)?.kind == Rival) return;
        Add(ia, ib, Rival, cause);
        Add(ib, ia, Rival, cause);
        string text = LM.Get("tie_cause_" + cause);
        a.Note(string.Format(LM.Get("bio_tie_rival"), b.Name, text), relatedActorId: b.Id, relatedIdentityId: ib.id, major: true);
        b.Note(string.Format(LM.Get("bio_tie_rival"), a.Name, text), relatedActorId: a.Id, relatedIdentityId: ia.id, major: true);
    }

    public static void MakePatron(Actor protege, Actor patron, string cause)
    {
        PersonalClanIdentity ip = protege?.GetPersonalIdentity(), ia = patron?.GetPersonalIdentity();
        if (ip == null || ia == null || ip.id == ia.id || TieOf(ip, ia.id) != null) return;
        Add(ip, ia, Patron, cause);
        Add(ia, ip, Protege, cause);
        BiographySystem.Note(protege, string.Format(LM.Get("bio_tie_patron"), patron.getName()), patron);
    }

    // 按人拜座主(一方没有实体，如纯净地图下的首辅、数据考生)：两边都在地图上的照上；不然按族谱记，生平记进人物视图
    public static void MakePatron(PersonView protege, PersonView patron, string cause)
    {
        if (protege.Body != null && patron.Body != null)
        {
            MakePatron(protege.Body, patron.Body, cause);
            return;
        }
        PersonalClanIdentity ip = protege.Identity, ia = patron.Identity;
        if (!protege.Alive || !patron.Alive || ip == null || ia == null || ip.id == ia.id || TieOf(ip, ia.id) != null) return;
        Add(ip, ia, Patron, cause);
        Add(ia, ip, Protege, cause);
        protege.Note(string.Format(LM.Get("bio_tie_patron"), patron.Name), relatedActorId: patron.Id, relatedIdentityId: ia.id,
            major: true);
    }

    // 要人被杀：死者在世的子与兄弟(至多三人)与凶手结下杀亲之仇
    public static void OnKinKilled(Actor victim, Actor killer) =>
        OnKinKilled(victim?.GetPersonalIdentity(), victim?.getName(), killer?.GetPersonalIdentity(), killer?.getName(),
            killer?.data != null ? killer.id : -1L);

    // 同上，按族谱(下手的是虚拟族人，见 RevengeAsData)
    public static void OnKinKilled(PersonalClanIdentity dead, string victimName, PersonalClanIdentity murderer, string killerName,
        long killerActorId)
    {
        if (dead == null || murderer == null || World.world == null) return;
        IEnumerable<PersonalClanIdentity> kin = SpecificClanManager.getChildren(dead).Select(pair => pair.Item2)
            .Concat(SpecificClanManager.GetSiblingsWithRelation(dead).Select(pair => pair.Item2));
        int count = 0;
        foreach (PersonalClanIdentity relative in kin)
        {
            if (count >= MaxAvengers) break;
            if (relative == null || !relative.is_alive || relative.id == murderer.id || relative.age < 12) continue;
            Add(relative, murderer, Rival, CauseKinKilled);
            Add(murderer, relative, Rival, CauseKinKilled);
            relative.RecordPersonalHistory(string.Format(LM.Get("bio_tie_kin_killed"), victimName, killerName),
                eventKey: "tie", relatedActorId: killerActorId, major: true);
            count++;
        }
    }

    public static PersonalTie TieOf(PersonalClanIdentity owner, long otherId) =>
        owner?.ties?.FirstOrDefault(tie => tie != null && tie.other == otherId);

    public static bool AreRivals(Actor a, Actor b) =>
        TieOf(a?.GetPersonalIdentity(), b?.GetPersonalIdentity()?.id ?? -1L)?.kind == Rival;

    // 在朝为官、在世的门生人数
    public static int ProtegesInOffice(Actor patron) =>
        patron == null ? 0 : CountProteges(patron.GetPersonalIdentity(), patron.kingdom?.GetEmpire());

    // 按人(座主没有实体，如纯净地图下的数据阁臣)：同一朝按官职所属认(见 FactionPeople.EmpireOf)
    public static int ProtegesInOffice(PersonView patron)
    {
        if (patron.Body != null) return ProtegesInOffice(patron.Body);
        return patron.Alive ? CountProteges(patron.Identity, FactionPeople.EmpireOf(patron)) : 0;
    }

    // 在 court 这一朝在任的门生：地图上的照实体；纯净地图下没有实体的数据官员按扩展数据记的在任、官职所属的朝廷
    private static int CountProteges(PersonalClanIdentity identity, Empire court)
    {
        if (identity?.ties == null) return 0;
        int count = 0;
        foreach (PersonalTie tie in identity.ties)
        {
            if (tie?.kind != Protege) continue;
            PersonalClanIdentity other = SpecificClanManager.getPerson(tie.other);
            Actor actor = other?._actor;
            if (actor?.data != null && actor.isAlive())
            {
                if (actor.IsOnOffice() && actor.kingdom?.GetEmpire() == court) count++;
                continue;
            }
            if (!PureMapMode.Enabled) continue;
            PersonView protege = PersonView.Of(other);
            if (protege.Virtual && protege.IsOnOffice() && FactionPeople.EmpireOf(protege) == court) count++;
        }
        return count;
    }

    #endregion

    #region 年度结算

    public static void Yearly()
    {
        if (World.world?.units == null) return;
        int acted = 0;
        foreach (Actor actor in World.world.units.ToList())
        {
            if (acted >= 12) break;
            PersonalClanIdentity identity = actor?.data == null || actor.isRekt() || !actor.isAlive() ? null : actor.GetPersonalIdentity();
            if (identity?.ties == null || identity.ties.Count == 0) continue;
            try
            {
                if (Act(actor, identity)) acted++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][恩怨] {actor.getName()} 结算失败: {exception.Message}");
            }
        }
        if (acted < 12) VirtualRevenge(12 - acted);
    }

    // 记着杀亲之仇的人(族谱身份)：读档后头一回年结扫一遍族谱，之后结仇时补记
    private static HashSet<long> Avengers;

    public static void ResetAvengers() => Avengers = null;

    // 报杀亲之仇的多是死者的子与兄弟，纯净地图下多是虚拟族人(以前年结只看地图上的人，仇结了永远报不了)：
    // 族谱里在世、仇人也在世的照样按 RevengeChance 掷，掷中了才把两人落成、照常报仇
    private static void VirtualRevenge(int budget)
    {
        if (Avengers == null)
        {
            Avengers = new HashSet<long>();
            foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values)
                if (person?.ties != null && person.ties.Exists(tie => tie?.kind == Rival && tie.cause == CauseKinKilled))
                    Avengers.Add(person.id);
        }
        foreach (long id in Avengers.ToList())
        {
            if (budget <= 0) return;
            PersonalClanIdentity avenger = SpecificClanManager.getPerson(id);
            PersonalTie tie = avenger?.ties?.FirstOrDefault(item => item?.kind == Rival && item.cause == CauseKinKilled);
            PersonalClanIdentity target = tie == null ? null : SpecificClanManager.getPerson(tie.other);
            if (avenger == null || !avenger.is_alive || tie == null || target == null || !target.is_alive)
            {
                Avengers.Remove(id);
                continue;
            }
            // 在地图上的照上面的年结走
            if (!KinRoster.Virtual(avenger) || avenger.age < 16 || UnityEngine.Random.value >= RevengeChance) continue;
            budget--;
            try
            {
                RevengeAsData(avenger, target);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][恩怨] {avenger.name} 报仇失败: {exception.Message}");
            }
        }
    }

    private static bool Act(Actor actor, PersonalClanIdentity identity)
    {
        foreach (PersonalTie tie in identity.ties.Where(tie => tie?.kind == Rival).ToList())
        {
            Actor rival = SpecificClanManager.getPerson(tie.other)?._actor;
            if (rival?.data == null || rival.isRekt() || !rival.isAlive()) continue;
            if (tie.cause == CauseKinKilled && UnityEngine.Random.value < RevengeChance) return Revenge(actor, rival);
            if (rival.isKing() && rival.kingdom == actor.kingdom && !actor.isKing() &&
                (CorpsSystem.IsGeneral(actor) || actor.IsOnOffice()) &&
                UnityEngine.Random.value < DefectChance * (AmbitionSystem.Wants(actor, AmbitionSystem.Throne) ? 2f : 1f) &&
                Defect(actor, rival)) return true;
            if (actor.IsOnOffice() && rival.IsOnOffice() && actor.kingdom?.GetEmpire() is Empire empire &&
                rival.kingdom?.GetEmpire() == empire && actor.renown >= rival.renown && UnityEngine.Random.value < FrameChance)
                return Frame(actor, rival);
        }
        return false;
    }

    // 构陷：使宿敌去职
    private static bool Frame(Actor actor, Actor rival)
    {
        OfficeObject office = rival.GetOffice();
        if (office == null) return false;
        office.RemoveActor();
        BiographySystem.Note(actor, string.Format(LM.Get("bio_tie_framed_other"), rival.getName()), rival);
        BiographySystem.Note(rival, string.Format(LM.Get("bio_tie_framed_by"), actor.getName()), actor);
        Record(actor.kingdom, string.Format(LM.Get("tie_frame_history"), actor.getName(), rival.getName()), actor);
        // 构陷得逞：暗中记一笔陷害(日后查办，见 LawEvents)
        LawEvents.Framed(actor);
        return true;
    }

    // 复仇：遣刺客
    private static bool Revenge(Actor actor, Actor rival)
    {
        float chance = RevengeSuccess * (rival.isKing() ? 0.5f : 1f);
        if (UnityEngine.Random.value < chance)
        {
            // 遣刺客杀人：同国(同一帝国)的记杀人，刺杀本国君主记谋反(暗中，日后查办，见 LawEvents)；死前判定
            LawEvents.Assassinated(actor, rival.kingdom, rival.isKing() && rival.kingdom == actor.kingdom);
            string text = string.Format(LM.Get("tie_revenge_history"), actor.getName(), rival.getName());
            BiographySystem.Note(actor, string.Format(LM.Get("bio_tie_revenge"), rival.getName()), rival);
            Record(rival.kingdom, text, rival);
            BiographySystem.Kill(rival, string.Format(LM.Get("death_cause_revenge"), actor.getName()), actor);
        }
        else
        {
            BiographySystem.Note(actor, string.Format(LM.Get("bio_tie_revenge_failed"), rival.getName()), rival);
            BiographySystem.Note(rival, string.Format(LM.Get("bio_tie_survived_assassin"), actor.getName()), actor);
        }
        return true;
    }

    // 虚拟族人遣刺客(地图上没有实体，不落成)：按数据了结——同 Revenge 的胜算与记罪，
    // 仇家在地图上的照常被杀，仇家是虚拟族人的按族谱处死(见 VirtualGenealogySystem.Kill)
    private static void RevengeAsData(PersonalClanIdentity avengerIdentity, PersonalClanIdentity targetIdentity)
    {
        PersonView actor = PersonView.Of(avengerIdentity), rival = PersonView.Of(targetIdentity);
        if (!actor.Alive || !rival.Alive) return;
        long rivalId = rival.Id, actorId = actor.Id;
        float chance = RevengeSuccess * (rival.IsKing ? 0.5f : 1f);
        if (UnityEngine.Random.value < chance)
        {
            // 死前判定(同 Revenge)：同国(同一帝国)的记杀人，刺杀本国君主记谋反
            LawEvents.Assassinated(actor, rival.Kingdom, rival.IsKing && rival.Kingdom == actor.Kingdom);
            string text = string.Format(LM.Get("tie_revenge_history"), actor.Name, rival.Name);
            actor.Note(string.Format(LM.Get("bio_tie_revenge"), rival.Name), relatedActorId: rivalId,
                relatedIdentityId: targetIdentity.id, major: true);
            Record(rival.Kingdom, text, rival.Body);
            string cause = string.Format(LM.Get("death_cause_revenge"), actor.Name);
            if (rival.Body != null)
            {
                // 同 BiographySystem.RecordKiller：死的是要人，下手的人记一笔，死者的子与兄弟与他结下杀亲之仇
                bool notable = BiographySystem.Notable(rival.Body);
                BiographySystem.Kill(rival.Body, cause);
                if (notable)
                {
                    actor.Note(string.Format(LM.Get("death_killer_record"), rival.Name), relatedActorId: rivalId,
                        relatedIdentityId: targetIdentity.id, major: true);
                    OnKinKilled(targetIdentity, rival.Name, avengerIdentity, actor.Name,
                        avengerIdentity.actor_id > 0 ? avengerIdentity.actor_id : actorId);
                }
            }
            else VirtualGenealogySystem.Kill(targetIdentity, cause, killer: actor);
        }
        else
        {
            actor.Note(string.Format(LM.Get("bio_tie_revenge_failed"), rival.Name), relatedActorId: rivalId,
                relatedIdentityId: targetIdentity.id, major: true);
            rival.Note(string.Format(LM.Get("bio_tie_survived_assassin"), actor.Name), relatedActorId: actorId,
                relatedIdentityId: avengerIdentity.id, major: true);
        }
    }

    // 投敌：与本国君主有仇，投奔正与本国交战的敌国
    private static bool Defect(Actor actor, Actor ruler)
    {
        Kingdom home = actor.kingdom;
        Kingdom enemy = home?.getWars().Where(war => war?.data != null && !war.hasEnded())
            .SelectMany(war => war.isAttacker(home) ? war._list_defenders : war._list_attackers)
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.capital?.data != null && !kingdom.capital.isRekt())
            .OrderByDescending(kingdom => kingdom.countCities()).FirstOrDefault();
        if (enemy == null) return false;
        CorpsSystem.LoseGeneral(actor);
        actor.GetOffice()?.RemoveActor();
        string text = string.Format(LM.Get("tie_defect_history"), actor.getName(), ruler.getName(), enemy.GetKingdomName());
        BiographySystem.Note(actor, string.Format(LM.Get("bio_tie_defected"), ruler.getName(), enemy.GetKingdomName()), ruler);
        Record(home, text, actor);
        actor.joinCity(enemy.capital);
        actor.setKingdom(enemy);
        return true;
    }

    private static void Record(Kingdom kingdom, string text, Actor actor)
    {
        if (kingdom == null) return;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, actor, kingdom);
        else EventRecorder.Record(kingdom, text, actor);
    }

    #endregion

    // 列传里的一句：座主、门生、宿敌
    public static string Describe(PersonalClanIdentity person)
    {
        if (person?.ties == null || person.ties.Count == 0) return "";
        var parts = new List<string>();
        foreach (PersonalTie tie in person.ties)
        {
            string name = SpecificClanManager.getPerson(tie?.other ?? -1L)?.name;
            if (tie == null || string.IsNullOrWhiteSpace(name)) continue;
            parts.Add(tie.kind switch
            {
                Patron => string.Format(LM.Get("biography_tie_patron"), name),
                Protege => string.Format(LM.Get("biography_tie_protege"), name),
                _ => string.Format(LM.Get("biography_tie_rival"), name, LM.Get("tie_cause_" + tie.cause))
            });
        }
        return parts.Count == 0 ? "" : string.Join(LM.Get("biography_tie_separator"), parts) + LM.Get("biography_period");
    }
}
