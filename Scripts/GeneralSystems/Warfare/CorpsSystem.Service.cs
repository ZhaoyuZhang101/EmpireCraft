using System.Linq;
using EmpireCraft.Scripts.Data;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封臣的兵期满回家、歇过了再来(见 FeudalService)。战时满编只增不减，只改兵源兵不会走，得在这里收放
public static partial class CorpsSystem
{
    // 各正规军按 ratio 收放：小于一的放归本乡，大于一的召回补上。佣兵、骑士团、义军、手动组建的、在船上的不动
    internal static void ScaleService(Kingdom kingdom, float ratio)
    {
        if (ratio <= 0f || Mathf.Approximately(ratio, 1f)) return;
        foreach (CorpsData corps in Of(kingdom).Where(corps => corps.order_id < 0 && !corps.militia && !corps.manual && !corps.fixed_size && !corps.embarked).ToList())
        {
            corps.full *= ratio;
            if (ratio < 1f) Demobilize(kingdom, corps, corps.strength * (1f - ratio));
            else if (corps.parent_id < 0 && corps.supply >= 0.5f) Reinforce(kingdom, corps, corps.strength * (ratio - 1f));
        }
        RebuildIndex();
    }
}
