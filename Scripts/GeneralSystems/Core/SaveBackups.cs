using System;
using System.IO;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 读档转换前备份整份存档(城主转纯数据、君主转纯数据共用，见 CityLeaders.Convert、KingdomRulers.Convert)：
// 存档目录整个复制到 EmpireCraftBackups 下(不放进存档目录里，免得原版当成一格存档)。
// 同一份存档只备一次：按存档文件最后写入的时间认——转换后没存档就退出的，下回读的还是这份旧档，不再整目录复制一遍；
// 存过了时间就变，换了世界存进同一格的也分得开。几种转换在同一回读档里先后发生的，头一种备过，后面的认出来不再备
public static class SaveBackups
{
    // label：写进备份目录名的缘由("城主转换前""君主转换前")。返回备份目录(已备过的返回原来那份；没备成为空)
    public static string Once(string root, string label)
    {
#if !EC_SERVER
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
        try
        {
            string name = Path.GetFileName(root.TrimEnd('/', '\\'));
            DateTime stamp = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(root))
            {
                DateTime written = File.GetLastWriteTime(file);
                if (written > stamp) stamp = written;
            }
            string folder = Path.Combine(UnityEngine.Application.persistentDataPath, "EmpireCraftBackups");
            string suffix = $"_{stamp:yyyyMMdd_HHmmss}";
            // 这份存档(同名、同一个最后写入时间)已经备过：不管当时是为哪种转换备的
            if (Directory.Exists(folder))
                foreach (string existing in Directory.GetDirectories(folder, name + "_*" + suffix))
                {
                    LogService.LogInfo($"[EmpireCraft] {label}这份存档已备份过: {existing}");
                    return existing;
                }
            string target = Path.Combine(folder, $"{name}_{label}{suffix}");
            CopyDirectory(root, target);
            LogService.LogInfo($"[EmpireCraft] {label}已备份存档: {target}");
            return target;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] {label}备份存档失败(照常转换): {exception.Message}");
        }
#endif
        return null;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
    }
}
