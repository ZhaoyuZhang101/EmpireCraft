using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.Layer
{
    // Persist the wartime identity before conquest can remove the empire or its ruler.
    public class DefeatedEmpireHouse
    {
        public long empire_id { get; set; }
        public long emperor_id { get; set; }
        public long royal_clan_id { get; set; }
        // 废帝的族谱身份(2026-12-01 第 6 期)：他并回人口又落成就换了单位编号，按身份认人；旧档为 -1，按单位编号认回补上
        // (见 Empire.RememberDefeatedEmpireHouse、Empire.BackfillPersonIdentities)
        public long emperor_identity_id { get; set; }

        public DefeatedEmpireHouse()
        {
            empire_id = emperor_id = royal_clan_id = emperor_identity_id = -1L;
        }
    }

    public static class AnlePeerageRules
    {
        public static int CandidatePriority(IEnumerable<DefeatedEmpireHouse> defeatedHouses,
            long grantingEmpireId, long actorId, long clanId, bool isResident, bool isRuler, long identityId = -1L)
        {
            if (actorId <= 0 || !isResident || isRuler || defeatedHouses == null) return 0;
            int priority = 0;
            foreach (var house in defeatedHouses.Where(h => h != null && h.empire_id > 0 && h.empire_id != grantingEmpireId))
            {
                if (house.emperor_id == actorId || identityId > 0 && house.emperor_identity_id == identityId) return 2;
                if (clanId > 0 && house.royal_clan_id == clanId) priority = 1;
            }
            return priority;
        }
    }
}
