using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.Diagnostics;

// 模组根目录里编译好的 DLL(EmpireCraft_Ver_<版本>.dll，发布时单独给一份，在线更新的包里自带)。
// 根目录只要有 dll，加载器就装上它、不再编译源码，而且有几个装几个。所以换了新版模组还留着旧 dll 的话，跑的一直是旧代码：
// 名字里的版本和 mod.json 对不上的一律挪开
public static class PrebuiltAssembly
{
    private const string Prefix = "EmpireCraft_Ver_";
    private const string RetiredSuffix = ".old";

    // 启动时：挪开版本不对的 dll(下次启动生效)。返回这次用的是不是编译好的 dll
    public static bool Tidy()
    {
        try
        {
            string folder = ModClass._declare.FolderPath;
            string[] found = Find(folder);
            if (found.Length == 0) return false;
            string version = JObject.Parse(File.ReadAllText(Path.Combine(folder, "mod.json"))).Value<string>("version")?.Trim();
            if (string.IsNullOrEmpty(version)) return true;
            foreach (string path in found)
            {
                if (Path.GetFileName(path).Equals(Prefix + version + ".dll", StringComparison.OrdinalIgnoreCase)) continue;
                string retired = path + RetiredSuffix;
                if (File.Exists(retired)) File.Delete(retired);
                File.Move(path, retired);
                LogService.LogWarning($"[EmpireCraft] {Path.GetFileName(path)} 和模组版本 {version} 对不上，已挪开；这次运行的可能是旧代码，请重启游戏");
            }
            return true;
        }
        catch (Exception error)
        {
            LogService.LogWarning("[EmpireCraft] 检查编译好的 DLL 失败：" + error.Message);
            return false;
        }
    }

    // 在线更新拼新目录时：旧版的 dll 和挪开的都不带过去
    public static void Remove(string folder)
    {
        foreach (string path in Find(folder)) File.Delete(path);
        foreach (string path in Directory.GetFiles(folder, Prefix + "*.dll" + RetiredSuffix)) File.Delete(path);
    }

    private static string[] Find(string folder) => Directory.GetFiles(folder, Prefix + "*.dll");
}
