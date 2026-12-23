using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.HelperFunc;

// 全部诉求类(TempFac_xxx、KingdomMind_xxx)，扫一遍记下来。
// 以前每读一条存下来的诉求都把游戏里所有程序集的所有类型重扫一遍，几十上百条就是几十上百遍，启动和读档都拖在这里
public static class TemporaryFactionTypes
{
    private static List<Type> _all;
    private static Dictionary<string, Type> _byName;
    private static int _assemblies;

    public static IReadOnlyList<Type> All()
    {
        Ensure();
        return _all;
    }

    public static Type Find(string className)
    {
        Ensure();
        return className != null && _byName.TryGetValue(className, out Type type) ? type : null;
    }

    // 后来又装进了程序集(别的模组)才重扫
    private static void Ensure()
    {
        Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
        if (_all != null && loaded.Length == _assemblies) return;
        List<Type> all = SafeTypeDiscovery.GetConcreteDerivedTypes(typeof(TemporaryFaction),
            loaded.Where(MayDerive), message => LogService.LogWarning(message)).ToList();
        var byName = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (Type type in all)
            if (!byName.ContainsKey(type.Name)) byName[type.Name] = type;
        _all = all;
        _byName = byName;
        _assemblies = loaded.Length;
    }

    // 诉求基类在本模组里：没引用本模组的程序集不可能有它的子类，不用翻
    private static bool MayDerive(Assembly assembly)
    {
        Assembly own = typeof(TemporaryFaction).Assembly;
        if (assembly == own) return true;
        try
        {
            if (assembly.IsDynamic) return false;
            string name = own.GetName().Name;
            return assembly.GetReferencedAssemblies().Any(reference => reference.Name == name);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
