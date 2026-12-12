using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城主改纯数据以后各处要的两样判断(2026-12-02 朝堂人物纯数据化第 7 期第 4 步，见 CityLeaders)：
//   · 这个实体是不是城主——纯净地图下城主是城官职的任上者，原版 City.leader 留空，为办事落成的、读档转换时留在地图上的城主
//     actor.isCityLeader() 都是假，排除城主(不拉去当兵、不改他的理念)的地方认不出；
//   · 城里还有没有人——纯净地图下城主也没有实体，多数城一个实体都没有，"城里没有单位"不再等于空城
public static class CityLeaderChecks
{
    // 原版城主实体，或纯净地图下城官职任上者的实体(见 CityLeaders.CityOf)。纯净地图下没在任的(绝大多数人)查一次扩展数据就返回，
    // 逐人筛的地方也用得起；不新建扩展数据
    public static bool IsCityLeaderPerson(this Actor actor)
    {
        if (actor?.data == null) return false;
        if (actor.isCityLeader()) return true;
        if (!PureMapMode.Enabled) return false;
        ActorExtension.ActorExtraData data = PersonExtras.Get(actor.data.id);
        return data != null && data.is_on_office && data.OfficeId > 0 && CityLeaders.CityOf(actor) != null;
    }

    // 城里有人：有实体，或(无小人模式)人口还在
    public static bool Peopled(City city) =>
        city?.data != null && !city.isRekt() &&
        (city.units?.Count > 0 || CityPopulationSystem.AbstractPopulationEnabled && CityPopulationSystem.GetTotal(city) >= 1f);
}
