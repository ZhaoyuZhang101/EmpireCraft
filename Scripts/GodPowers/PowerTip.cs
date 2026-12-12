using NeoModLoader.General;

namespace EmpireCraft.Scripts.GodPowers;

// 神力点下去的回应(用户 2026-12-13 "人机交互友好型ui")：做成了说做成了什么，没做成说为什么，不许点了没动静
public static class PowerTip
{
    public static void Say(string key, params object[] args) =>
        WorldTip.showNow(args.Length == 0 ? LM.Get(key) : string.Format(LM.Get(key), args), false, "top", 3f);

    // 没做成：提示原因，返回 false 让神力按没生效处理
    public static bool Fail(string key, params object[] args)
    {
        Say(key, args);
        return false;
    }
}
