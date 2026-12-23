using EmpireCraft.Scripts.HelperFunc;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.System;
public static class HistoryRecordSystem
{
    private static long FindRecordActorId(Empire empire, Dictionary<string, string> recordInfo)
    {
        if (recordInfo != null && recordInfo.TryGetValue("actor_id", out string actorIdText) &&
            long.TryParse(actorIdText, out long actorId)) return actorId;
        if (recordInfo == null || !recordInfo.TryGetValue("actor", out string actorName) ||
            string.IsNullOrWhiteSpace(actorName)) return -1L;

        // 皇帝按人认(纯数据皇帝没有实体，见 KingdomRulers)
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        if (emperor.Exists && (emperor.Name == actorName || emperor.Body?.data.name == actorName))
        {
            return emperor.Id;
        }
        Actor actor = World.world?.units?.FirstOrDefault(unit => unit != null &&
            (unit.getName() == actorName || unit.data.name == actorName));
        return actor?.id ?? -1L;
    }

    // 这会儿全国的城名单；同这一朝上一条一样就共用那一份(城多的国家条条另存，内存里全是城名)
    private static List<string> CityNames(Empire empire, EmpireCraftHistory page)
    {
        List<string> names = empire.cities_list.Select(city => city.name).ToList();
        List<string> last = page?.descriptions?.LastOrDefault()?.cities;
        return last != null && HistoryPageConverter.Same(last, names) ? last : names;
    }

    private static List<string> GetPreviousFinalCities(this Empire empire)
    {
        if (empire?.data?.history == null || empire.data.history.Count <= 0)
        {
            return new List<string>();
        }

        for (int i = empire.data.history.Count - 1; i >= 0; i--)
        {
            var history = empire.data.history[i];
            if (history?.descriptions == null || history.descriptions.Count <= 0)
            {
                continue;
            }

            for (int j = history.descriptions.Count - 1; j >= 0; j--)
            {
                var description = history.descriptions[j];
                if (description?.cities == null)
                {
                    continue;
                }

                return new List<string>(description.cities);
            }
        }

        return new List<string>();
    }

    // 废了君主制的国家(共和国或近代政体，同 FeudalVassalService.IsPostMonarchy)、没有复辟帝制：
    // 建政、元首就任照现代写法(以前史书里"某某在某地加冕为某某人民共和国的皇帝")
    public static bool WritesAsHeadOfState(Empire empire) =>
        empire?.data != null && !RestorationSystem.IsProclaimed(empire) &&
        (RepublicSystem.IsRepublic(empire) || empire.CoreKingdom?.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.Modern);

    public static string HeadOfStateTitle(Empire empire)
    {
        string title = RepublicSystem.GetHeadOfStateTitle(empire);
        return string.IsNullOrWhiteSpace(title) ? LM.Get("head_of_state") : title;
    }

    public static void RecordHistory(this Empire empire, EmpireHistoryType type = default, Dictionary<string, string> recordInfo = null,
        string directContent = null, long actorId = -1L, long kingdomId = -1L, bool prepend = false)
    {
        if (empire == null || empire.isRekt()) return;
        if (empire.data == null) return;
        recordInfo ??= new Dictionary<string, string>();
        // 藩国之君称王不称帝(见 KingWording)
        directContent = KingWording.Of(empire, directContent);
        if (!string.IsNullOrEmpty(directContent))
        {
            // 皇位空缺(先帝已崩、新君未立)：写进先帝那一朝的末尾
            EmpireCraftHistory vacancyPage = VacancyPage(empire);
            // 同一句已经写在本朝最近几条里(先写史书又发日志的事件)：不重复写
            List<HistoryDescription> recent = (vacancyPage ?? empire.data.currentHistory)?.descriptions;
            if (recent != null)
                for (int i = recent.Count - 1; i >= 0 && i >= recent.Count - 8; i--)
                    if (recent[i]?.description == directContent) return;
            LogService.LogInfo(directContent);
            string kind = WorldChronicle.KindOfCaller();
            if (vacancyPage != null)
            {
                vacancyPage.descriptions.Add(new HistoryDescription
                {
                    time = VacancyTime(vacancyPage),
                    cities = CityNames(empire, vacancyPage),
                    description = directContent,
                    timestamp = World.world.getCurWorldTime(),
                    actor_id = actorId,
                    kingdom_id = kingdomId,
                    kind = kind
                });
                return;
            }
            if (empire.data.currentHistory == null)
            {
                empire.data.currentHistory = new EmpireCraftHistory
                {
                    id = empire.EmperorPerson.Id,
                    empire_name = empire.GetEmpireName(),
                    empire_full_name = empire.GetEmpireFullName(),
                    dynasty_name = empire.GetEmpireName(),
                    royal_surname = EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(empire.EmperorPerson)?.name ?? "",
                    year_name = empire.data.year_name,
                    emperor = empire.EmperorPerson.Name,
                    descriptions = new List<HistoryDescription>(),
                    is_first = false,
                    is_republic = RepublicSystem.IsRepublic(empire),
                    office_title = RepublicSystem.IsRepublic(empire) ? RepublicSystem.GetHeadOfStateTitle(empire) : "",
                    styled_king = VassalCourt.IsCourt(empire)
                };
            }
            var description = new HistoryDescription
            {
                time = empire.GetYearNameWithTime(),
                cities = CityNames(empire, empire.data.currentHistory),
                description = directContent,
                timestamp = World.world.getCurWorldTime(),
                actor_id = actorId,
                kingdom_id = kingdomId,
                kind = kind
            };
            if (prepend) empire.data.currentHistory.descriptions.Insert(0, description);
            else empire.data.currentHistory.descriptions.Add(description);
            return;
        }
        string id = "";
        // 现代国家(共和国或近代政体、未复辟帝制，见 WritesAsHeadOfState)建政：不写"称帝""加冕为某国皇帝""即位为国王"
        bool modernFounding = (type is EmpireHistoryType.new_empire_history_west or EmpireHistoryType.new_empire_history or
                                  EmpireHistoryType.new_kingdom_history_west) &&
                              WritesAsHeadOfState(empire);
        // 换元首也一样：写"就任某某"，不写"加冕为皇帝"(以前只排除了共和国，近代政体的国家换人照写加冕)
        bool modernAccession = !modernFounding &&
                               (type is EmpireHistoryType.new_emperor_history_west or EmpireHistoryType.new_emperor_history or
                                   EmpireHistoryType.new_king_history_west) &&
                               WritesAsHeadOfState(empire);
        if ((modernFounding || modernAccession) && recordInfo != null) recordInfo["office"] = HeadOfStateTitle(empire);
        switch (modernFounding ? EmpireHistoryType.new_empire_history_west : type)
        {
            case EmpireHistoryType.new_empire_history_west:
                id = modernFounding ? "history_new_government" : "history_new_empire_west";
                break;
            case EmpireHistoryType.new_empire_history:
                id = "history_new_empire";
                break;
            case EmpireHistoryType.new_emperor_history_west:
                id = "history_new_emperor_west";
                break;
            case EmpireHistoryType.new_kingdom_history_west:
                id = "history_new_kingdom_west";
                break;
            case EmpireHistoryType.new_king_history_west:
                id = "history_new_king_west";
                break;
            case EmpireHistoryType.new_emperor_history:
                id = "history_new_emperor";
                break;
            case EmpireHistoryType.emperor_die_history:
                id = "history_empire_die";
                break;
            case EmpireHistoryType.emperor_left_history:
                id = "history_empire_left";
                break;
            case EmpireHistoryType.powerful_minister_history:
                id = "history_powerful_minister";
                break;
            case EmpireHistoryType.give_posthumous_to_previous_emperor_history:
                id = "history_name_previous_emperor";
                break;
            case EmpireHistoryType.join_empire_history:
                id = "history_be_vassal";
                break;
            case EmpireHistoryType.change_capital_history:
                id = "history_change_capital";
                break;
            case EmpireHistoryType.back_to_original_capital_history:
                id = "history_back_to_original_capital";
                break;
            case EmpireHistoryType.rebuild_empire_history:
                id = "history_refund_empire";
                break;
            case EmpireHistoryType.war_declared_history:
                id = "history_war_declared";
                break;
            case EmpireHistoryType.war_ended_attacker_victory_history:
                id = "history_war_ended_attacker_victory";
                break;
            case EmpireHistoryType.war_ended_defender_victory_history:
                id = "history_war_ended_defender_victory";
                break;
            case EmpireHistoryType.war_ended_peace_history:
                id = "history_war_ended_peace";
                break;
            case EmpireHistoryType.join_taken_alliance_history:
                id = "history_join_taken_alliance";
                break;
            case EmpireHistoryType.leave_taken_alliance_history:
                id = "history_leave_taken_alliance";
                break;
            default:
                return;
        }
        if (modernAccession) id = "history_new_head_of_state";
        if (!string.IsNullOrEmpty(id))
        {
            string template = LM.Get(id) ?? "";
            string replacedText = Regex.Replace(template, @"\$(\w+)\$", m =>
            {
                var key = m.Groups[1].Value;
                return recordInfo.TryGetValue(key, out var v) ? v : m.Value;
            });
            replacedText = KingWording.Of(empire, replacedText);
            EmpireCraftHistory vacancyPage = VacancyPage(empire);
            if (vacancyPage != null)
            {
                vacancyPage.descriptions.Add(new HistoryDescription
                {
                    time = VacancyTime(vacancyPage),
                    cities = CityNames(empire, vacancyPage),
                    description = replacedText,
                    timestamp = World.world.getCurWorldTime(),
                    actor_id = actorId > 0 ? actorId : FindRecordActorId(empire, recordInfo),
                    kingdom_id = kingdomId,
                    kind = KindOf(type)
                });
                return;
            }
            if (empire.data.currentHistory == null)
            {
                empire.data.currentHistory = new EmpireCraftHistory
                {
                    id = empire.EmperorPerson.Id,
                    empire_name = empire.GetEmpireName(),
                    empire_full_name = empire.GetEmpireFullName(),
                    dynasty_name = empire.GetEmpireName(),
                    royal_surname = EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(empire.EmperorPerson)?.name ?? "",
                    year_name = empire.data.year_name,
                    emperor = empire.EmperorPerson.Name,
                    descriptions = new List<HistoryDescription>(),
                    is_first = false,
                    is_republic = RepublicSystem.IsRepublic(empire),
                    office_title = RepublicSystem.IsRepublic(empire) ? RepublicSystem.GetHeadOfStateTitle(empire) : "",
                    styled_king = VassalCourt.IsCourt(empire)
                };
            }
            var description = new HistoryDescription
            {
                time = empire.GetYearNameWithTime(),
                cities = CityNames(empire, empire.data.currentHistory),
                description = replacedText,
                timestamp = World.world.getCurWorldTime(),
                actor_id = actorId > 0 ? actorId : FindRecordActorId(empire, recordInfo),
                kingdom_id = kingdomId,
                kind = KindOf(type)
            };
            if (prepend) empire.data.currentHistory.descriptions.Insert(0, description);
            else empire.data.currentHistory.descriptions.Add(description);
        }
    }
    
    private static string KindOf(EmpireHistoryType type) => type switch
    {
        EmpireHistoryType.war_declared_history or EmpireHistoryType.war_ended_attacker_victory_history or
            EmpireHistoryType.war_ended_defender_victory_history or EmpireHistoryType.war_ended_peace_history => WorldChronicle.War,
        EmpireHistoryType.join_empire_history or EmpireHistoryType.join_taken_alliance_history or
            EmpireHistoryType.leave_taken_alliance_history => WorldChronicle.Diplomacy,
        EmpireHistoryType.change_capital_history or EmpireHistoryType.back_to_original_capital_history => WorldChronicle.Realm,
        EmpireHistoryType.powerful_minister_history => WorldChronicle.Court,
        _ => WorldChronicle.Throne
    };

    // 皇位空缺时的史书页：先帝那一朝(已收进 history)；有在位皇帝或本朝页已开时为空
    private static EmpireCraftHistory VacancyPage(Empire empire)
    {
        if (empire.data.currentHistory != null || empire.data.history == null || empire.data.history.Count == 0) return null;
        if (empire.HasEmperorPerson()) return null;
        EmpireCraftHistory last = empire.data.history[empire.data.history.Count - 1];
        if (last == null) return null;
        last.descriptions ??= new List<HistoryDescription>();
        return last;
    }

    // 空位期间没有年号纪年：沿用先帝年号，记"某年号某年(空位)"之后的时间
    private static string VacancyTime(EmpireCraftHistory page)
    {
        string last = page.descriptions.LastOrDefault(description => !string.IsNullOrEmpty(description?.time))?.time;
        return string.IsNullOrEmpty(last) ? Date.getDate(World.world.getCurWorldTime()) : last;
    }

    public static void RecordNewEmperorHistory(this Empire empire, bool isNew)
    {
        // 新君按人认：君主改纯数据的国即位后原版 king 是空的(Empire.Emperor 为空)，读国官职上的人(见 KingdomRulers)
        PersonView emperor = empire.EmperorPerson;
        // 即位过程中(篡位后果、分裂等)已经为新君写下的记事：并进新开的一页，不随旧页丢掉
        EmpireCraftHistory early = empire.data.currentHistory;
        List<HistoryDescription> carried = early?.descriptions != null &&
                                           (early.id <= 0 || early.id == emperor.Id)
            ? early.descriptions : null;
        //记录历史
        empire.data.currentHistory = new EmpireCraftHistory
        {
            id = emperor.Id,
            empire_name = empire.GetEmpireName(),
            empire_full_name = empire.GetEmpireFullName(),
            dynasty_name = empire.GetEmpireName(),
            royal_surname = EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(emperor)?.name ?? "",
            year_name = empire.data.year_name,
            emperor = emperor.Name,
            miaohao_name = "",
            shihao_name = "",
            initial_cities = empire.GetPreviousFinalCities(),
            descriptions = new List<HistoryDescription>(),
            is_first = isNew,
            is_republic = RepublicSystem.IsRepublic(empire),
            office_title = RepublicSystem.IsRepublic(empire) ? RepublicSystem.GetHeadOfStateTitle(empire) : "",
            styled_king = VassalCourt.IsCourt(empire)
        };
        // 废立、兵变、争位、篡位上台的，记下怎么继的位(见 PrinceStruggleSystem.Note)，并在本朝开头写明
        var coreData = empire.CoreKingdom?.GetOrCreate();
        string accession = "";
        if (coreData != null)
        {
            if (coreData.succession_note_actor == emperor.Id ||
                coreData.succession_note_identity > 0 && coreData.succession_note_identity == emperor.Identity?.id)
                accession = empire.data.currentHistory.succession_note = coreData.succession_note ?? "";
            coreData.succession_note = "";
            coreData.succession_note_actor = -1L;
            coreData.succession_note_identity = -1L;
        }
        if (!string.IsNullOrEmpty(accession) && LM.Has("accession_history_" + accession))
            empire.data.currentHistory.descriptions.Add(new HistoryDescription
            {
                time = empire.GetYearNameWithTime(),
                cities = CityNames(empire, empire.data.currentHistory),
                description = string.Format(LM.Get("accession_history_" + accession), emperor.Name),
                timestamp = World.world.getCurWorldTime(),
                actor_id = emperor.Id,
                kind = WorldChronicle.Throne
            });
        if (carried != null) empire.data.currentHistory.descriptions.AddRange(carried);
        ReignRecordSystem.OnReignStart(empire);
        if (RepublicSystem.IsRepublic(empire)) return;
        // 寄居诸镇的天子在那座城即位，迁驾路上的在刚走过的那座城(见 HegemonCourt.CourtCity)
        string place = HegemonCourt.CourtCity(empire)?.GetCityName() ?? "";
        if (empire.data.has_year_name)
        {
            empire.RecordHistory(EmpireHistoryType.new_emperor_history, new Dictionary<string, string>()
            {
                ["actor"] = emperor.Name,
                ["place"] = place,
                ["year_name"] = empire.data.year_name,
            });
        }
        else
        {
            empire.RecordHistory(WesternTitles.FoundsAsKingdom(empire, empire.CoreKingdom ?? emperor.Kingdom)
                ? EmpireHistoryType.new_king_history_west : EmpireHistoryType.new_emperor_history_west, new Dictionary<string, string>()
            {
                ["actor"] = emperor.Name,
                ["place"] = place
            });
        }
        
    }
}
