using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 世家子弟的仕途落到真实官职上(用户 2026-12-14 "新增真正的官员席位"一项里带的)：
// 仕途到了地方一档补一座朝廷直辖城的长官，到了中枢一档补中枢的空缺；丢了官，把补上的那个官职交还。
// 弹劾成了，挑一位积弊最重的同僚真的交律法议罪。任免、名单都用官员席位那一套(见 TerminalHost.Official)。
// 边将本来就按所统的军定职(见 TerminalHost.General)，不另接。
public static partial class TerminalHost
{
    private const int GentryLocalTier = 2, GentryCourtTier = 4;

    private static void GentrySeatSync(PersonView me, GentryRecord record)
    {
        if (!me.Alive || RulingRealm(me) != null) return;
        Empire court = me.Kingdom?.GetEmpire();
        OfficeObject held = me.GetOffice();
        if (record.office < GentryLocalTier)
        {
            // 只收回这里补给他的官；别处得来的(朝廷任命、举荐)不动
            if (record.seat > 0 && held != null && held.OfficeID == record.seat)
            {
                string old = OfficialPostName(held, held.is_local && held.meta_object is City city ? city : null);
                OfficialRelease(me, held);
                if (old.Length > 0) GLog(record, string.Format(LM.Get("terminal_gentry_log_unseat"), old));
            }
            record.seat = -1;
            return;
        }
        if (court == null || held != null || CityLeaders.CityOf(me) != null) return;
        OfficeObject post = record.office >= GentryCourtTier
            ? CourtOffices(court).FirstOrDefault(office => !office.GetHolder().Exists && office.Accepts(me))
            : null;
        post ??= CourtCities(court).OrderByDescending(city => city.getPopulationPeople()).Select(city => city.GetOffice())
            .FirstOrDefault(office => office != null && !office.GetHolder().Exists && office.Accepts(me));
        if (post == null) return;
        post.SetPerson(me);
        if (me.GetOffice() != post) return;
        record.seat = post.OfficeID;
        FactionPeople.InvalidateHolders();
        GLog(record, string.Format(LM.Get("terminal_gentry_log_seat"), OfficialPostName(post, post.is_local && post.meta_object is City seat ? seat : null)));
    }

    // 弹劾成了：同朝里积弊最重的一位交部议罪，两人结怨。没有够得上的人就只是风闻
    private static string GentryImpeachReal(PersonView me)
    {
        Empire court = me.Kingdom?.GetEmpire();
        if (court == null) return "";
        (PersonView person, string post, City city) worst = default;
        double most = OfficialSeatRules.Config.gentry_impeach_venal;
        foreach ((PersonView person, string post, City city) in OfficialPeers(me, court, 24))
        {
            long kin = person.Identity?.id ?? -1L;
            if (kin > 0 && OfficialTaken(kin, null)) continue;
            double venal = Venal(person, city);
            if (venal <= most) continue;
            most = venal;
            worst = (person, post, city);
        }
        if (!worst.person.Exists) return "";
        PersonalTieSystem.MakeRivals(me, worst.person, PersonalTieSystem.CauseImpeached);
        Kingdom venue = worst.person.Kingdom ?? court.CoreKingdom;
        LawEnforcementContext done = EmpireLawSystem.Prosecute(worst.person, LawType.贪污, venue, "law_reason_official_impeach", null, me);
        return done == null ? "" : string.Format(LM.Get("terminal_gentry_r_impeach_real"), worst.post, worst.person.Name);
    }
}
