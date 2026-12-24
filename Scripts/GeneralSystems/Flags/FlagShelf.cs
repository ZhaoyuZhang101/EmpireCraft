using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 旗库：自制的国旗存在本机 mods_config/EmpireCraft/flags.json，不跟存档走：所有存档共用一个库，换国家、更新模组都还在。
// 存进来、取出去的都是副本，库里那份不会被改到
public static partial class FlagShelf
{
    public const int Most = 200, NameLimit = 16;

    public sealed class Entry
    {
        public string name = "";
        // 归哪个文化、哪个理念(PartyIdeology 的名字)用，空 = 全部文化、不限理念；used = 自己挂出去(见 FlagShelf.Issue)
        public string culture = "", ideology = "";
        public bool used = true;
        public FlagDesign design;
        internal string Key;
    }

    private static readonly JsonShelf<Entry> Shelf = new("旗库", () => FilePath, Clean);

    // 库里变过一回加一
    public static int Version => Shelf.Version;

    // 后存的在前
    public static IReadOnlyList<Entry> All => (IReadOnlyList<Entry>)Load() ?? Array.Empty<Entry>();

    // 存在哪个目录，空 = 加载器的设置目录(测试另指)
    public static string Folder;

    private static string FilePath => Path.Combine(Folder ?? Path.Combine(ModClass.ModsConfigFolder(), "EmpireCraft"), "flags.json");

    // 两面旗一样不一样按写进文件的内容比：没用上的项(无底托时的底托色)不写文件，不能拿 Signature 比
    // 跟着国号走的字，各国取的字形不一样，也不算
    public static string KeyOf(FlagDesign design)
    {
        if (design.Live())
        {
            design = design.Copy();
            foreach (FlagItem item in design.items)
                if (item.live) item.glyphs = null;
        }
        return JsonConvert.SerializeObject(design);
    }

    public static Entry Find(FlagDesign design)
    {
        if (design == null || All.Count == 0) return null;
        string key = KeyOf(design);
        return All.FirstOrDefault(entry => entry.Key == key);
    }

    // 答不了的原因(语言键)，存好了为 null；同一面旗再存一次只是改名
    public static string Keep(FlagDesign design, string name, string culture = "")
    {
        if (design == null || Load() is not { } all) return "flagmk_shelf_failed";
        if (Find(design) is { } same) return Rename(same, name) ? null : "flagmk_shelf_failed";
        if (all.Count >= Most) return "flagmk_shelf_full";
        Entry entry = new() { name = Named(name), culture = culture ?? "", design = design.Copy(), Key = KeyOf(design) };
        return Shelf.Add(entry) ? null : "flagmk_shelf_failed";
    }

    public static bool Rename(Entry entry, string name)
    {
        name = Named(name);
        return name.Length == 0 || name == entry.name || Change(entry, changed => changed.name = name);
    }

    // 改名字、文化、理念、挂不挂；没存上就改回去
    public static bool Change(Entry entry, Action<Entry> change)
    {
        (string name, string culture, string ideology, bool used) = (entry.name, entry.culture, entry.ideology, entry.used);
        change(entry);
        if (Save()) return true;
        (entry.name, entry.culture, entry.ideology, entry.used) = (name, culture, ideology, used);
        return false;
    }

    public static bool Drop(Entry entry) => Shelf.Drop(entry);

    // 下回用到时重新读文件
    public static void Forget() => Shelf.Forget();

    private static string Named(string name)
    {
        name = (name ?? "").Trim();
        return name.Length > NameLimit ? name.Substring(0, NameLimit) : name;
    }

    private static List<Entry> Load() => Shelf.Load();

    private static bool Save() => Shelf.Save();
}
