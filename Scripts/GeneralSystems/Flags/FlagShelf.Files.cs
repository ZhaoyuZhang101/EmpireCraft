using System;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 旗库的导出、导入：一面旗一个文件，放在旗库旁边的 flags 目录；别人给的文件放进同一个目录再导入(用户 2026-12-18 转群友"直接导出文件")
public static partial class FlagShelf
{
    // 一面旗的文件几千字节，超出这么大的不是旗
    private const int LargestFile = 256 * 1024;

    public static string FilesFolder => Path.Combine(Path.GetDirectoryName(FilePath), "flags");

    // 存成的文件，没存成为 null。同名的是同一面就盖掉，不是同一面另起编号
    public static string Export(Entry entry)
    {
        try
        {
            Directory.CreateDirectory(FilesFolder);
            char[] banned = Path.GetInvalidFileNameChars();
            string name = new string(entry.name.Select(ch => banned.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
            if (name.Length == 0) name = "flag";
            string path = Path.Combine(FilesFolder, name + ".json");
            for (int i = 2; File.Exists(path) && ReadFile(path)?.Key != entry.Key; i++) path = Path.Combine(FilesFolder, $"{name} {i}.json");
            File.WriteAllText(path, JsonConvert.SerializeObject(entry));
            return path;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 旗没导出成：{exception.Message}");
            return null;
        }
    }

    // 把目录里库里还没有的都收进来，答收了几面；bad = 读不成旗的文件数。库满了就停，没存上答 -1
    public static int Import(out int bad)
    {
        bad = 0;
        if (Load() is not { } all) return -1;
        int before = all.Count;
        Entry[] old = all.ToArray();
        try
        {
            Directory.CreateDirectory(FilesFolder);
            foreach (string path in Directory.GetFiles(FilesFolder, "*.json").OrderBy(File.GetLastWriteTimeUtc))
            {
                if (ReadFile(path) is not { } entry) bad++;
                else if (all.Count < Most && all.All(other => other.Key != entry.Key)) all.Insert(0, entry);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 旗文件目录读不出来：{exception.Message}");
        }
        int added = all.Count - before;
        if (added == 0 || Save()) return added;
        all.Clear();
        all.AddRange(old);
        return -1;
    }

    // 别人给的文件什么都可能有：太大的、不是旗的、画不出来的都不收
    private static Entry ReadFile(string path)
    {
        try
        {
            if (new FileInfo(path).Length > LargestFile) return null;
            Entry entry = JsonConvert.DeserializeObject<Entry>(File.ReadAllText(path));
            if (!Clean(entry) || FlagForge.Flag(new FlagSpec { Custom = entry.design, Name = "" }) == null) return null;
            if (entry.name.Length == 0) entry.name = Named(Path.GetFileNameWithoutExtension(path));
            return entry;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 不是旗的文件 {Path.GetFileName(path)}：{exception.Message}");
            return null;
        }
    }

    // 补上缺的、收住出格的数；没有旗面的答 false
    private static bool Clean(Entry entry)
    {
        if (entry?.design == null) return false;
        entry.name = Named(entry.name);
        entry.culture ??= "";
        entry.ideology = Enum.TryParse(entry.ideology, out PartyIdeology _) ? entry.ideology : "";
        FlagDesign design = entry.design = entry.design.Copy();   // 顺带去掉空的件、补上空的清单
        design.layout ??= "plain";
        design.shape ??= "Plain";
        design.trim ??= "none";
        design.items.RemoveAll(item => string.IsNullOrEmpty(item.kind));
        if (design.items.Count > FlagDesign.MostItems) design.items.RemoveRange(FlagDesign.MostItems, design.items.Count - FlagDesign.MostItems);
        static float Within(float value, float least, float most) => float.IsNaN(value) ? least : Math.Max(least, Math.Min(most, value));
        foreach (FlagItem item in design.items)
        {
            item.x = Within(item.x, 0f, 60f);
            item.y = Within(item.y, 0f, 40f);
            item.size = Within(item.size, FlagMaker.LeastSize, FlagMaker.MostSize);
            item.stretch = item.stretch > 0f ? Within(item.stretch, 1f / FlagMaker.MostStretch, FlagMaker.MostStretch) : 1f;
            item.turn = Within(item.turn, -360f, 360f);
            item.holder ??= "none";
            item.text ??= "";
            item.font ??= "";
        }
        entry.Key = KeyOf(design);
        return true;
    }
}
