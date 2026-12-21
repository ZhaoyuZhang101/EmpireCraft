using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 有实体的人的理念坐标(见 IdeologyAxes)：坐标是本体，personal_ideology 是它落在哪片地方的地名。
// 直接指定理念(建党、入党、立宪、神力……，见 Set)时落在那个理念的锚点附近；每年的漂移走 SetPoint
public static partial class IdeologyPopulationSystem
{
    // 标准正态随机数(主线程)
    private static float Gauss() => IdeologyAxes.Gaussian(1f - UnityEngine.Random.value, UnityEngine.Random.value);

    // 锚点附近的一个落点
    public static IdeologyPoint Near(PartyIdeology ideology) =>
        IdeologyAxes.Jitter(IdeologyAxes.Anchor(ideology), IdeologyAxes.Rules.set_jitter, Gauss);

    // 一组人里的某一个：在这组人的重心附近散开
    public static IdeologyPoint Scatter(IdeologyPoint center) =>
        IdeologyAxes.Jitter(center, IdeologyAxes.Rules.background_spread, Gauss);

    // 这个人的坐标。旧档、刚分到理念的人还没有，按地名的锚点补上
    public static IdeologyPoint GetPoint(Actor actor)
    {
        if (actor == null) return default;
        PartyIdeology ideology = Get(actor);
        ActorExtension.ActorExtraData data = actor.GetOrCreate();
        if (data.ideology_axes?.Length >= IdeologyAxes.Count) return IdeologyPoint.From(data.ideology_axes);
        IdeologyPoint point = Near(ideology).Stored();
        data.ideology_axes = point.ToArray();
        return point;
    }

    // 换坐标，顺带改地名(地名由调用方按坐标判好，见 IdeologyAxes.Relabel)
    public static void SetPoint(Actor actor, IdeologyPoint point, PartyIdeology ideology)
    {
        if (actor == null || actor.isRekt()) return;
        ActorExtension.ActorExtraData data = actor.GetOrCreate();
        WritePoint(data, point);
        string label = ideology.ToString();
        if (data.personal_ideology == label) return;
        data.personal_ideology = label;
        SyncTrait(actor, ideology);
        if (actor.city != null) DominantCache.Remove(actor.city);
    }

    private static void WritePoint(ActorExtension.ActorExtraData data, IdeologyPoint point)
    {
        point = point.Stored();
        if (data.ideology_axes?.Length >= IdeologyAxes.Count) point.CopyTo(data.ideology_axes);
        else data.ideology_axes = point.ToArray();
    }
}
