using System;
using System.Reflection;

namespace EmpireCraft.Scripts.HelperFunc;

// 按全名找别的模组(WarBox、ModernMod)里的类型，没装返回 null。
// 不用 AccessTools.TypeByName：它找不到时把所有程序集的全部类型列一遍，没装对应模组的人每找一次卡两百多毫秒；
// 按全名逐个程序集取只是查表。名字要写全(带命名空间)
public static class LoadedType
{
    public static Type Find(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return null;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = assembly.GetType(fullName, false);
            if (type != null) return type;
        }
        return null;
    }
}
