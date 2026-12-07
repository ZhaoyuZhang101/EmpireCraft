namespace EmpireCraft.Scripts.HelperFunc;

// 虚拟帧号(见 SimStepMergePatch)：原版模拟每跑一遍加上这一遍合并了几帧，没合并时与帧数同步(每帧加一)。
// 按帧号轮转的模组钩子(CityPatch.city_update)用它：一遍合并了几帧，就把这几帧里轮到的一并做掉，按世界时间算查的次数不变。
// 合并补丁没装上(独立核心、找不到原版方法)时照旧读 Time.frameCount
public static class SimTicks
{
    private static int _frame;
    private static bool _driven;
    // 这一遍原版模拟合并了几帧(没合并为 1)
    public static int Span { get; private set; } = 1;

    public static int Frame => _driven ? _frame : UnityEngine.Time.frameCount;

    internal static void Advance(int span)
    {
        if (!_driven)
        {
            _driven = true;
            _frame = UnityEngine.Time.frameCount - 1;
        }
        if (span < 1) span = 1;
        _frame += span;
        Span = span;
    }
}
