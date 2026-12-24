using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方贵族：同样走世家这一套(产业、部曲、朝堂、恩怨)，但身份只看爵位与封地，不看百年两城、有没有人做官。
//   · 族中有人做封建国的君主(王、公爵、边疆伯爵、伯爵)、做伯爵领的城主，或持着朝廷封的世爵，就是贵族，等级照最高的爵；
//     家道再败，封地在就是贵族；
//   · 各支各有封地就各是一家，不像华夏世家同源合算一家；没有爵的支脉、平民富户至多是乡绅；
//   · 骑士是末等贵族：本文化行骑士制度，乡绅家的田产够养甲马，或家里有人替主君当差带兵，就是骑士，不算在世家贵族里；
//   · 封地丢了，血统还认三代(失地贵族)，其间重得封地照旧；三代过后沦为乡绅；
//   · 主教领、教区、自由市、朝廷派官的辖区不是世袭封地，不算。
// 没行封建制的西方国家(共和、元首制)仍照门第定名门。
public static partial class GentrySystem
{
    // 读档、开局头一轮只定身份，不补记史书
    private static bool _noblesQuiet = true;

    private static bool Hereditary(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() &&
        kingdom.GetRegime()?.type == RegimeType.Feudalism && kingdom.GetKingdomType() is not (KingdomType.Feudalism_free_city or
            KingdomType.Feudalism_prince_bishopric or KingdomType.Feudalism_diocese or KingdomType.Feudalism_intendancy or
            KingdomType.Feudalism_papal_state or KingdomType.Feudalism_order_state);

    private const string KnighthoodNode = "western_knighthood";

    // 养得起甲马的乡绅家，或替主君当差带兵的人家：estate 为不看爵位时的门第
    private static bool Knightly(SpecificClan clan, float estate, bool serving)
    {
        bool knight = clan.noble_title == NobilityRules.Knight;
        return (serving || estate >= (knight ? NobilityRules.KnightKeeps : NobilityRules.KnightEstate)) && Seat(clan)?.kingdom is Kingdom realm && Hereditary(realm) &&
               InstitutionSystem.IsEnacted(CultureService.GetInstitutionCulture(realm), KnighthoodNode);
    }

    // 这一族是不是按爵位论贵族
    public static bool IsNobility(SpecificClan clan) => clan != null && LineOf(clan) == "Roma" &&
        (clan.noble_title > NobilityRules.None || Seat(clan)?.kingdom?.GetRegime()?.type == RegimeType.Feudalism);

    // 这个人眼下的爵级
    private static int TitleOf(PersonView person)
    {
        if (person.IsKing)
        {
            Kingdom realm = person.Kingdom;
            return !Hereditary(realm) ? NobilityRules.None : realm.GetKingdomType() switch
            {
                KingdomType.Feudalism_empire or KingdomType.Feudalism_kingdom => NobilityRules.King,
                KingdomType.Feudalism_grand_duchy or KingdomType.Feudalism_duchy => NobilityRules.Duke,
                KingdomType.Feudalism_march => NobilityRules.Margrave,
                _ => NobilityRules.Count
            };
        }
        return person.IsCityLeader && Hereditary(person.City?.kingdom) ? NobilityRules.Count : NobilityRules.None;
    }

    // 每年评门第时先定爵级(在 Observe 之后)
    private static void TendNobility(SpecificClan clan, float estate)
    {
        double now = World.world.getCurWorldTime();
        int held = Facts.TryGetValue(clan.id, out HouseFacts facts) ? facts.title : NobilityRules.None;
        if (HoldsPeerage(clan)) held = Mathf.Max(held, clan.house.peerage.king ? NobilityRules.King : NobilityRules.OfStep(clan.house.peerage.step));
        if (held == NobilityRules.None && Knightly(clan, estate, facts != null && (facts.office || facts.arms))) held = NobilityRules.Knight;
        int before = clan.noble_title;
        // 旧档里按门第列的名门：没有封地的从今年起算失地贵族
        if (before == NobilityRules.None && held <= NobilityRules.Knight && clan.gentry && clan.noble_lost_at < 0d) before = NobilityRules.Landless;
        if (held > NobilityRules.Knight) clan.noble_lost_at = -1d;
        else if (NobilityRules.IsPeer(before) && (clan.noble_lost_at < 0d || now < clan.noble_lost_at)) clan.noble_lost_at = now;
        int title = NobilityRules.Next(held, before, clan.noble_lost_at < 0d ? 0f : Date.getYearsSince(clan.noble_lost_at));
        clan.noble_title = title;
        // 失地满三代的由 Demote 记
        if (_noblesQuiet || title == before || before == NobilityRules.Landless && title <= NobilityRules.Knight) return;
        string key = title == NobilityRules.Knight ? "noble_knighted_history" : title == NobilityRules.None ? "noble_unhorsed_history"
            : before == NobilityRules.None ? "noble_title_up_history" : title == NobilityRules.Landless ? "noble_fief_lost_history"
            : before == NobilityRules.Landless ? "noble_restored_history" : title > before ? "noble_title_up_history" : "noble_title_down_history";
        string text = string.Format(LM.Get(key), JunWang(clan), GradeName(clan));
        NoteClan(clan, "clan_history_gentry_grade", text);
        LogService.LogInfo("[EmpireCraft][贵族] " + text);
    }

    // 各支各算：有爵(连失地三代以内的)就是贵族，没有就是乡绅、骑士
    private static void RankNobles(IEnumerable<SpecificClan> clans)
    {
        foreach (SpecificClan clan in clans)
        {
            bool noble = NobilityRules.IsPeer(clan.noble_title);
            if (noble && !clan.gentry) Promote(clan, null, _noblesQuiet);
            else if (!noble && clan.gentry) Demote(clan, _noblesQuiet);
            clan.gentry_revision = HouseRevision;
        }
    }

    private static string NobleName(int title) => LM.Get("noble_title_" + title);
}
