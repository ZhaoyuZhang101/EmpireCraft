using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GamePatches;

// 原版窗口改道到模组窗口的公共基类(文化、宗教、战争、王国共用)：
// 不逐个接管铭牌、地块、列表、人物窗口里的各种链接，只拦它们最终都会走到的 ScrollWindow.showWindow("<原版窗口id>")。
// 子类只答两件事：拦哪个窗口(VanillaId)、此刻选中的对象能不能用模组窗口打开(TryOpen，打开了答 true)。
//   · 模组窗口里的「原版界面」按钮走 ShowVanilla，放行这一次；
//   · 已经停在这个原版窗口里时不改道：原版窗口左右翻到下一个对象，仍留在原版窗口。
public abstract class VanillaWindowRedirect : GamePatch
{
    private static readonly Dictionary<string, VanillaWindowRedirect> Registry = new(StringComparer.Ordinal);
    private static bool _patched;
    private static bool _allowOnce;

    public ModDeclare declare { get; set; }

    protected abstract string VanillaId { get; }

    protected abstract bool TryOpen();

    public void Initialize()
    {
        Registry[VanillaId] = this;
        if (_patched) return;
        _patched = true;
        // showWindow 有多个重载：凡是第一个参数是窗口 id 字符串的都挂上同一个前缀
        var prefix = new HarmonyMethod(AccessTools.Method(typeof(VanillaWindowRedirect), nameof(RedirectPrefix)));
        var harmony = new Harmony(nameof(VanillaWindowRedirect));
        List<MethodInfo> methods = AccessTools.GetDeclaredMethods(typeof(ScrollWindow))
            .Where(method => method.Name == nameof(ScrollWindow.showWindow) && method.IsStatic &&
                             method.GetParameters().FirstOrDefault()?.ParameterType == typeof(string)).ToList();
        foreach (MethodInfo method in methods) harmony.Patch(method, prefix: prefix);
        if (methods.Count == 0) LogService.LogWarning("[EmpireCraft] 未找到 ScrollWindow.showWindow，原版窗口改道未生效。");
    }

    protected static void ShowVanilla(string id)
    {
        _allowOnce = true;
        try
        {
            ScrollWindow.showWindow(id);
        }
        finally
        {
            _allowOnce = false;
        }
    }

    public static bool RedirectPrefix(string __0)
    {
        if (_allowOnce || __0 == null || !Registry.TryGetValue(__0, out VanillaWindowRedirect redirect)) return true;
        try
        {
#if !EC_SERVER
            if (ScrollWindow.isWindowActive() && ScrollWindow.isCurrentWindow(__0)) return true;
#endif
            return !redirect.TryOpen();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 打开模组窗口代替原版 {__0} 失败，改用原版窗口: {exception.Message}");
            return true;
        }
    }
}
