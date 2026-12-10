using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EmpireCraft.Scripts.Enums;
public enum EmpireHistoryType
{
    new_empire_history,
    new_empire_history_west,
    new_emperor_history,
    new_emperor_history_west,
    emperor_die_history,
    emperor_left_history,
    powerful_minister_history,
    join_empire_history,
    give_posthumous_to_previous_emperor_history,
    change_capital_history,
    back_to_original_capital_history,
    rebuild_empire_history,
    war_declared_history,
    war_ended_attacker_victory_history,
    war_ended_defender_victory_history,
    war_ended_peace_history,
    join_taken_alliance_history,
    leave_taken_alliance_history,
    // 西方封建制只称王的开国、继位(见 WesternTitles)
    new_kingdom_history_west,
    new_king_history_west
}
